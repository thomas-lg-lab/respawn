using Respawn.Games.Ports;

namespace Respawn.Games.Services;

/// <summary>The wished games' prices, asked a few games at a time per country on a schedule of their own.</summary>
public sealed class PriceService(
    IPriceStore prices,
    ISnapshotStore snapshots,
    IUnitOfWork work,
    IEnumerable<IPriceSource> sources,
    PriceGate gate,
    PriceOptions options,
    TimeProvider clock) : IPriceService
{
    public async Task<IReadOnlyList<string>> GetDueAsync(CancellationToken ct)
    {
        if (Source() is not { } source)
        {
            return [];
        }

        var now = clock.GetUtcNow();
        var due = await prices.ListCountriesDueAsync(source.Source, DefaultCountry, PriceSchedule.DueBefore(now), now - PriceSchedule.RetryAfter, now, ct);
        return [.. due.Where(country => !(gate.FailedAt(country) > now - PriceSchedule.RetryAfter)).Order(StringComparer.Ordinal)];
    }

    public async Task<PricesRead?> ReadAsync(string country, CancellationToken ct)
    {
        if (Source() is not { } source || StoreCountries.Normalize(country) is not { } code)
        {
            return null;
        }

        var now = clock.GetUtcNow();
        using var turn = gate.TryBegin(code, now, PriceSchedule.RetryAfter);
        if (turn is null)
        {
            return null;
        }

        var read = 0;
        try
        {
            var due = await prices.ListDueAsync(
                source.Source, code, DefaultCountry, PriceSchedule.DueBefore(now), now - PriceSchedule.RetryAfter, now, PriceSchedule.EntriesPerTurn, ct);
            if (due.Count == 0)
            {
                return null;
            }

            string? currency = null;
            foreach (var some in due.Chunk(Math.Max(1, source.GamesPerRequest)))
            {
                var reading = await source.ReadPricesAsync(code, [.. some.Select(entry => entry.ExternalId)], currency, ct);
                currency ??= reading.Currency;

                // Kept batch by batch: a store that stops answering half-way does not cost what it said. A game
                // the answer leaves out keeps what was known of it, and goes to the back of the queue: a store
                // that never names it does not hold back the games after it.
                PriceRecord[] records =
                    [.. some.Select(entry => new PriceRecord(entry.StoreEntryId, reading.Items.GetValueOrDefault(entry.ExternalId)))];
                await work.RunAsync(
                    async () =>
                    {
                        foreach (var answer in reading.Answers)
                        {
                            await snapshots.AddAsync(
                                new RawSnapshot(Guid.CreateVersion7(), source.Source, answer.Kind, answer.TakenAt, clock.GetUtcNow(), null, answer.Payload),
                                ct);
                        }

                        await prices.RecordAsync(code, now, records, ct);
                    },
                    ct);
                read += records.Count(record => record.Item is not null);
            }

            gate.Succeeded(code);
            return new PricesRead(read);
        }
        catch (SourceException ex)
        {
            gate.Failed(code, clock.GetUtcNow());
            return new PricesRead(read, ex.Error, Details.Cut(ex.Message));
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // Not the store's doing (the prices could not be kept, say): left alone for as long, so the schedule
            // does not run into it again at every turn. The schedule says what it was.
            gate.Failed(code, clock.GetUtcNow());
            throw;
        }
    }

    public Task<OwnerCountry> GetCountryAsync(Guid ownerId, CancellationToken ct) => CountryOfAsync(prices, options, ownerId, ct);

    public async Task<PriceHistory> GetHistoryAsync(Guid ownerId, Guid gameId, CancellationToken ct)
    {
        var country = await CountryOfAsync(prices, options, ownerId, ct);
        return new PriceHistory(country, await prices.ListHistoryAsync(gameId, country.Country, ct));
    }

    public async Task<OwnerCountry> SetCountryAsync(Guid ownerId, string country, CancellationToken ct)
    {
        var code = StoreCountries.Normalize(country) ?? throw new GamesException(GamesError.UnknownCountry);
        await prices.SetCountryAsync(ownerId, code, clock.GetUtcNow(), ct);
        return new OwnerCountry(code, Chosen: true);
    }

    /// <summary>The country an owner's prices are in: theirs, or the instance's while they chose none.</summary>
    internal static async Task<OwnerCountry> CountryOfAsync(IPriceStore prices, PriceOptions options, Guid ownerId, CancellationToken ct) =>
        await prices.FindCountryAsync(ownerId, ct) is { } chosen && StoreCountries.Normalize(chosen) is { } code
            ? new OwnerCountry(code, Chosen: true)
            : new OwnerCountry(DefaultOf(options), Chosen: false);

    /// <summary>The instance's country, as the host checked it; Steam's own should it not be one.</summary>
    private static string DefaultOf(PriceOptions options) => StoreCountries.Normalize(options.Country) ?? PriceOptions.DefaultCountry;

    private string DefaultCountry => DefaultOf(options);

    /// <summary>The store whose wishlists are read: Steam's alone today, the one store prices are read of.</summary>
    private IPriceSource? Source() => sources.FirstOrDefault();
}

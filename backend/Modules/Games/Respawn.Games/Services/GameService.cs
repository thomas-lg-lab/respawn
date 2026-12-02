using Respawn.Games.Ports;

namespace Respawn.Games.Services;

/// <summary>One game as an owner sees it: the catalogue's record and what their library says of it.</summary>
public sealed class GameService(
    ICatalogue catalogue,
    ILibraryStore library,
    IEnumerable<ILibrarySource> sources,
    IGameDataSource gameData,
    TimeProvider clock) : IGameService
{
    public async Task<IReadOnlyList<Credit>> GetCreditsAsync(CancellationToken ct) =>
        gameData.HasAccess || await catalogue.HasGameDataAsync(ct)
            ? [new Credit(gameData.Source, gameData.Label, gameData.Home)]
            : [];

    public async Task<GameView> GetGameAsync(Guid ownerId, Guid gameId, CancellationToken ct)
    {
        var game = await catalogue.FindGameAsync(gameId, ct)
            ?? throw new GamesException(GamesError.UnknownGame);
        var facts = (await catalogue.FindGameFactsAsync([gameId], ct)).GetValueOrDefault(gameId);

        // The whole library, as a rank is a place in it: one reading, a row per game owned.
        var games = OwnedGames.Of(await library.ListAsync(ownerId, ct), sources, clock.GetUtcNow());
        var owned = games.FirstOrDefault(other => other.GameId == gameId);
        return new GameView(
            game with
            {
                // An order that does not change from one answer to the next.
                Stores =
                [
                    .. game.Stores
                        .OrderBy(store => store.Source, StringComparer.Ordinal)
                        .ThenBy(store => store.ExternalId, StringComparer.Ordinal),
                ],
            },
            owned,
            Rank(owned, games),
            RemovedGames.Of(await library.ListRemovedAsync(ownerId, gameId, ct)).SingleOrDefault(),
            await CoversAsync(ownerId, gameId, ct),
            facts is { } said
                ? new GameDataSaid(
                    gameData.Source, said.Url, said.Genres, said.Themes, said.Summary, said.TimeToBeat, said.ReleasedOn,
                    await SimilarAsync(gameId, said.Similar ?? [], games, ct))
                : null,
            await catalogue.HasHeroAsync(gameId, ct),
            // In the library, with the status its sessions give it while none was set; outside, what was said.
            owned?.Standing ?? await library.FindStandingAsync(ownerId, gameId, ct));
    }

    public async Task<GameStanding> SetStatusAsync(
        Guid ownerId, Guid gameId, GameStatus? status, DateTimeOffset? since, CancellationToken ct)
    {
        _ = await catalogue.FindGameAsync(gameId, ct) ?? throw new GamesException(GamesError.UnknownGame);
        await library.SetStatusAsync(ownerId, gameId, status, NotAfterNow(since), ct);
        return await StandingAsync(ownerId, gameId, ct);
    }

    public async Task<GameStanding> SetEndlessAsync(Guid ownerId, Guid gameId, bool endless, CancellationToken ct)
    {
        _ = await catalogue.FindGameAsync(gameId, ct) ?? throw new GamesException(GamesError.UnknownGame);
        await library.SetEndlessAsync(ownerId, gameId, endless, clock.GetUtcNow(), ct);
        return await StandingAsync(ownerId, gameId, ct);
    }

    public async Task<GameStanding> SetFavouriteAsync(
        Guid ownerId, Guid gameId, bool favourite, DateTimeOffset? since, CancellationToken ct)
    {
        _ = await catalogue.FindGameAsync(gameId, ct) ?? throw new GamesException(GamesError.UnknownGame);
        await library.SetFavouriteAsync(ownerId, gameId, favourite, NotAfterNow(since), ct);
        return await StandingAsync(ownerId, gameId, ct);
    }

    public async Task SetAsideAsync(Guid ownerId, Guid gameId, bool setAside, CancellationToken ct)
    {
        _ = await catalogue.FindGameAsync(gameId, ct) ?? throw new GamesException(GamesError.UnknownGame);
        await library.SetAsideAsync(ownerId, gameId, setAside, clock.GetUtcNow(), ct);
    }

    public async Task<GameStanding> SetNotFinishedAsync(Guid ownerId, Guid gameId, bool notFinished, CancellationToken ct)
    {
        _ = await catalogue.FindGameAsync(gameId, ct) ?? throw new GamesException(GamesError.UnknownGame);
        var playtime = notFinished ? await PlayedAsync(ownerId, gameId, ct) : (TimeSpan?)null;
        await library.SetNotFinishedAsync(ownerId, gameId, playtime, clock.GetUtcNow(), ct);
        return await StandingAsync(ownerId, gameId, ct);
    }

    public async Task<GameStanding> PutBackNotFinishedAsync(
        Guid ownerId, Guid gameId, NotFinishedAnswer answer, CancellationToken ct)
    {
        _ = await catalogue.FindGameAsync(gameId, ct) ?? throw new GamesException(GamesError.UnknownGame);
        // Kept as an answer of now would be: of a game of the library, played, and never more than it was.
        var played = await PlayedAsync(ownerId, gameId, ct);
        var playtime = answer.Playtime < played ? answer.Playtime : played;
        await library.SetNotFinishedAsync(ownerId, gameId, playtime, NotAfterNow(answer.At), ct);
        return await StandingAsync(ownerId, gameId, ct);
    }

    /// <summary>The time the owner played a game of their library, which an answer not finished keeps.</summary>
    /// <exception cref="GamesException"><see cref="GamesError.NotInLibrary"/>, <see cref="GamesError.NotPlayed"/>.</exception>
    private async Task<TimeSpan> PlayedAsync(Guid ownerId, Guid gameId, CancellationToken ct)
    {
        var owned = OwnedGames.Of(await library.ListGameAsync(ownerId, gameId, ct), sources, clock.GetUtcNow())
            .SingleOrDefault() ?? throw new GamesException(GamesError.NotInLibrary);
        // A game never played would keep no time, and its answer would hold nothing back.
        return owned.Playtime is { } played && played > TimeSpan.Zero
            ? played
            : throw new GamesException(GamesError.NotPlayed);
    }

    /// <summary>A date given to put something back, in UTC as the database keeps it, or now: never one to
    /// come.</summary>
    private DateTimeOffset NotAfterNow(DateTimeOffset? at)
    {
        var now = clock.GetUtcNow();
        return at is { } given && given < now ? given.ToUniversalTime() : now;
    }

    /// <summary>What the owner says of a game, with the status its sessions give it while none was set,
    /// as its page and the library read it: a status taken away is answered by the one the sessions give
    /// back. The game's own entries carry what was said with them, read in one statement: the rest of
    /// the library is not read.</summary>
    private async Task<GameStanding> StandingAsync(Guid ownerId, Guid gameId, CancellationToken ct) =>
        OwnedGames.Of(await library.ListGameAsync(ownerId, gameId, ct), sources, clock.GetUtcNow())
            .SingleOrDefault()?.Standing
        ?? await library.FindStandingAsync(ownerId, gameId, ct);

    /// <summary>How many games close to one its page lists.</summary>
    public const int SimilarShown = 4;

    /// <summary>The games of the library the database lists as close to this one, in its order, each
    /// once and never the game itself: the first few the owner has.</summary>
    private async Task<IReadOnlyList<SimilarGame>> SimilarAsync(
        Guid gameId, IReadOnlyList<string> similar, List<OwnedGame> games, CancellationToken ct)
    {
        if (similar.Count == 0)
        {
            return [];
        }

        var catalogued = await catalogue.FindGamesOfGameDataAsync(similar, ct);
        var owned = games.ToDictionary(game => game.GameId);
        List<OwnedGame> close =
        [
            .. similar
                .SelectMany(id => catalogued.GetValueOrDefault(id) ?? [])
                .Where(id => id != gameId)
                .Distinct()
                .Select(id => owned.GetValueOrDefault(id))
                .OfType<OwnedGame>()
                .Take(SimilarShown),
        ];
        if (close.Count == 0)
        {
            return [];
        }

        var facts = await catalogue.FindGameFactsAsync([.. close.Select(game => game.GameId)], ct);
        // The cover each row shows is the one its owner chose while it still is one, as in the library.
        return
        [
            .. (await catalogue.WithChosenCoversAsync(close, gameData.Source, ct)).Select(game => new SimilarGame(
                game, facts.GetValueOrDefault(game.GameId)?.TimeToBeat?.Normally)),
        ];
    }

    public async Task<GameCovers> ChooseCoverAsync(Guid ownerId, Guid gameId, string? source, CancellationToken ct)
    {
        _ = await catalogue.FindGameAsync(gameId, ct) ?? throw new GamesException(GamesError.UnknownGame);
        var sources = await CoverSourcesAsync(gameId, ct);
        if (source is not null && !sources.Contains(source, StringComparer.Ordinal))
        {
            throw new GamesException(GamesError.NoSuchCover);
        }

        // The game's own cover is no choice: it is what the game shows to whoever chose none, and it
        // follows the sources when they change.
        var chosen = source == sources.FirstOrDefault() ? null : source;
        await library.SetCoverChoiceAsync(ownerId, gameId, chosen, clock.GetUtcNow(), ct);
        return new GameCovers(sources, chosen);
    }

    /// <summary>The covers of a game, and the owner's choice while it is still one of them.</summary>
    private async Task<GameCovers> CoversAsync(Guid ownerId, Guid gameId, CancellationToken ct)
    {
        var sources = await CoverSourcesAsync(gameId, ct);
        return new GameCovers(sources, CoverOrigins.Chosen(sources, await library.FindCoverChoiceAsync(ownerId, gameId, ct)));
    }

    /// <summary>The sources a game has a cover from, in the order its own cover is looked for: the
    /// stores that said where theirs is, then the game database when it gives one.</summary>
    private async Task<IReadOnlyList<string>> CoverSourcesAsync(Guid gameId, CancellationToken ct) =>
        ((await catalogue.FindCoverOriginsAsync([gameId], ct)).GetValueOrDefault(gameId) ?? CoverOrigins.None)
            .Sources(gameData.Source);

    /// <summary>The game's place among those launched, the most played first. Two games played as long
    /// share a position, and the next one is counted after both.</summary>
    private static GameRank? Rank(OwnedGame? game, List<OwnedGame> games)
    {
        if (game is null || !OwnedGames.Launched(game))
        {
            return null;
        }

        var launched = games.Where(OwnedGames.Launched).ToList();
        var playtime = game.Playtime ?? TimeSpan.Zero;
        return new GameRank(1 + launched.Count(other => (other.Playtime ?? TimeSpan.Zero) > playtime), launched.Count);
    }
}

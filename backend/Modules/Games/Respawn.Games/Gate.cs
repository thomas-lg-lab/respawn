namespace Respawn.Games;

/// <summary>What is on its way, in this process: one thing at a time per key (a linked account, a
/// store). A turn is taken, and given back when it is disposed.</summary>
/// <typeparam name="TKey">What a turn is taken on.</typeparam>
public sealed class Turns<TKey>
    where TKey : notnull
{
    private readonly HashSet<TKey> _taken = [];

    /// <summary>Takes the turn on that key; null when it is taken already.</summary>
    public IDisposable? TryTake(TKey key)
    {
        lock (_taken)
        {
            return _taken.Add(key) ? new Turn(this, key) : null;
        }
    }

    /// <summary>Whether a turn is taken on that key.</summary>
    public bool IsTaken(TKey key)
    {
        lock (_taken)
        {
            return _taken.Contains(key);
        }
    }

    private void Release(TKey key)
    {
        lock (_taken)
        {
            _taken.Remove(key);
        }
    }

    private sealed class Turn(Turns<TKey> turns, TKey key) : IDisposable
    {
        private int _released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
            {
                turns.Release(key);
            }
        }
    }
}

/// <summary>What is on its way for the linked accounts, in this process, and when each thing was last
/// tried: a linked account is worked on by one at a time, and what was tried is not tried again at once.
/// Each use has a gate of its own, one for the whole app, which runs as one replica; a restart forgets
/// it, and so does the unlinking of an account.</summary>
/// <typeparam name="TTry">What a try is remembered by: the linked account, or the account and why.</typeparam>
public abstract class Gate<TTry> : IAccountGate
    where TTry : notnull
{
    private readonly Turns<Guid> _turns = new();
    private readonly Dictionary<TTry, DateTimeOffset> _tried = [];

    /// <summary>Takes the account; null when it is taken already. Disposing the turn gives it back.</summary>
    public IDisposable? TryTake(Guid linkedAccountId) => _turns.TryTake(linkedAccountId);

    /// <summary>Takes the account for a try, and remembers the try from <paramref name="now"/>; null when
    /// the account is taken already, or when that was tried less than <paramref name="retryAfter"/> ago.
    /// Disposing the turn gives the account back.</summary>
    public IDisposable? TryBegin(Guid linkedAccountId, TTry tried, DateTimeOffset now, TimeSpan retryAfter)
    {
        var turn = _turns.TryTake(linkedAccountId);
        if (turn is null)
        {
            return null;
        }

        lock (_tried)
        {
            if (_tried.TryGetValue(tried, out var at) && at > now - retryAfter)
            {
                turn.Dispose();
                return null;
            }

            _tried[tried] = now;
        }

        return turn;
    }

    /// <summary>Whether something is on its way for that account in this process.</summary>
    public bool IsRunning(Guid linkedAccountId) => _turns.IsTaken(linkedAccountId);

    /// <summary>When that was last tried, since the app started; null when it was not, or was forgotten.</summary>
    public DateTimeOffset? TriedAt(TTry tried)
    {
        lock (_tried)
        {
            return _tried.TryGetValue(tried, out var at) ? at : null;
        }
    }

    public void Tried(TTry tried, DateTimeOffset at)
    {
        lock (_tried)
        {
            _tried[tried] = at;
        }
    }

    /// <summary>Forgets when that was last tried: something kept says it from now on.</summary>
    public void Forget(TTry tried)
    {
        lock (_tried)
        {
            _tried.Remove(tried);
        }
    }

    /// <summary>Forgets all that is remembered of an account that was unlinked.</summary>
    public virtual void ForgetAccount(Guid linkedAccountId)
    {
        lock (_tried)
        {
            foreach (var tried in _tried.Keys.Where(tried => AccountOf(tried) == linkedAccountId).ToList())
            {
                _tried.Remove(tried);
            }
        }
    }

    /// <summary>The account a try was of.</summary>
    protected abstract Guid AccountOf(TTry tried);
}

/// <summary>A gate that remembers something of each linked account, all of which goes when the account
/// is unlinked.</summary>
public interface IAccountGate
{
    /// <summary>Forgets all that is remembered of an account that was unlinked.</summary>
    void ForgetAccount(Guid linkedAccountId);
}

/// <summary>What is on its way for the stores, in this process, and when each store could last not be
/// read: one turn at a time per store, and none again at once after a failure. Each use has a gate of its
/// own, one for the whole app; a restart forgets it.</summary>
public abstract class StoreGate
{
    private readonly Turns<string> _turns = new();

    /// <summary>When the store could last not be read, while no turn went through since.</summary>
    public abstract DateTimeOffset? FailedAt(string store);

    /// <summary>Takes the store for a turn; null when it is taken already, or when it could not be read
    /// less than <paramref name="retryAfter"/> ago. Disposing the turn gives the store back.</summary>
    public IDisposable? TryBegin(string store, DateTimeOffset now, TimeSpan retryAfter)
    {
        var turn = _turns.TryTake(store);
        if (turn is not null && FailedAt(store) > now - retryAfter)
        {
            turn.Dispose();
            return null;
        }

        return turn;
    }
}

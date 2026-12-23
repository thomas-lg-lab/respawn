using System.Globalization;
using System.Text;

namespace Respawn.Games;

/// <summary>Words of a wish understood: the features they ask for, any of which will do, or a length.</summary>
/// <param name="Words">The words as they were written.</param>
/// <param name="Features">What they ask a game to be made of, as the library names it: empty when the library has
/// none of it, or when they say a length alone.</param>
/// <param name="Length">The length they ask for, if they say one.</param>
public sealed record WishTerm(string Words, IReadOnlyList<TasteFeature> Features, GameLength? Length);

/// <summary>What an owner feels like playing, read from their words (<see cref="Wishes.Read"/>).</summary>
/// <param name="Understood">The terms understood, in the order they were written.</param>
/// <param name="Unknown">The words neither the library nor <see cref="Wishes"/> know, as they were written.</param>
public sealed record Wish(IReadOnlyList<WishTerm> Understood, IReadOnlyList<string> Unknown)
{
    /// <summary>The lengths asked for: a game of any of them will do; none asks for no length.</summary>
    public IReadOnlySet<GameLength> Lengths { get; } =
        Understood.Where(term => term.Length is not null).Select(term => term.Length!.Value).ToHashSet();

    /// <summary>The terms that ask for what a game is made of: a game is kept by how many of them it answers.</summary>
    public IReadOnlyList<WishTerm> Asked { get; } =
        [.. Understood.Where(term => term.Length is null)];
}

/// <summary>
/// Searching the backlog by what one feels like playing, a first try with no outside service: the words are matched
/// against the library's own vocabulary (the names of its stores' tags, its genres and its themes, in English as the
/// sources give them) and a closed list of everyday words, in French and English, for the same things and for a
/// length. A wish keeps the candidates of the next games that answer it, ordered by how well, then by the taste.
/// </summary>
public static class Wishes
{
    /// <summary>The longest wish read, in characters.</summary>
    public const int MostCharacters = 200;

    /// <summary>The longest run of words looked up as one name: "turn based strategy tbs".</summary>
    private const int LongestName = 5;

    /// <summary>How much the taste weighs against the match, which goes from 0 to 1: enough to order the games
    /// that answer as well, never enough to place one that answers less before one that answers more by much.</summary>
    public const double TasteWeight = 0.25;

    /// <summary>The everyday words and what they mean: names of the library (tags first, then genres and themes),
    /// or a length. A name the library does not have is skipped; words that name nothing the library has are
    /// still understood, and answered by no game.</summary>
    private static readonly (string[] Words, string[] Names, GameLength? Length)[] Everyday =
    [
        (["court", "courte", "courts", "courtes", "short", "quick", "rapide", "soiree", "une soiree", "evening", "an evening", "petit", "small"], [], GameLength.Short),
        (["moyen", "moyenne", "medium"], [], GameLength.Medium),
        (["long", "longue", "longs", "longues", "gros", "big"], [], GameLength.Long),
        (["coop", "co op", "cooperatif", "cooperative", "a deux", "a plusieurs", "entre amis", "avec des amis", "with friends"], ["Co-op", "Online Co-Op", "Local Co-Op"], null),
        (["multi", "multijoueur", "multiplayer", "en ligne", "online"], ["Multiplayer", "Online PvP", "PvP", "Massively Multiplayer"], null),
        (["solo", "seul", "single player", "singleplayer"], ["Singleplayer"], null),
        (["detente", "relax", "relaxant", "relaxing", "reposant", "calme", "chill", "cosy", "cozy", "zen", "tranquille", "doux", "paisible"], ["Relaxing", "Cozy", "Casual", "Wholesome"], null),
        (["difficile", "dur", "exigeant", "hard", "difficult", "challenge", "challenging", "souls"], ["Difficult", "Souls-like"], null),
        (["histoire", "scenario", "narratif", "narrative", "story", "recit"], ["Story Rich", "Choices Matter", "Narration"], null),
        (["horreur", "peur", "flippant", "effrayant", "scary", "horror"], ["Horror", "Psychological Horror", "Survival Horror"], null),
        (["drole", "humour", "rigolo", "marrant", "funny", "humor", "comedie"], ["Funny", "Comedy"], null),
        (["enigme", "enigmes", "reflexion", "casse tete", "puzzle", "logique"], ["Puzzle", "Logic"], null),
        (["strategie", "strategy"], ["Strategy", "Turn-Based Strategy", "RTS", "Grand Strategy"], null),
        (["tour par tour", "turn based"], ["Turn-Based", "Turn-Based Strategy", "Turn-Based Tactics", "Turn-Based Combat"], null),
        (["temps reel", "real time"], ["RTS", "Real Time Tactics", "Real-Time with Pause"], null),
        (["tactique", "tactical"], ["Tactical", "Turn-Based Tactics", "Real Time Tactics"], null),
        (["plateforme", "plateformes", "platformer"], ["Platformer", "Platform", "2D Platformer", "3D Platformer"], null),
        (["course", "courses", "voiture", "voitures", "racing"], ["Racing", "Driving"], null),
        (["sport", "foot", "football"], ["Sports", "Sport"], null),
        (["combat", "baston", "fighting"], ["Fighting", "Beat 'em up", "Hack and slash/Beat 'em up"], null),
        (["tir", "shoot", "shooter", "fps"], ["Shooter", "FPS", "Third-Person Shooter"], null),
        (["monde ouvert", "open world"], ["Open World"], null),
        (["exploration", "explorer", "explore"], ["Exploration"], null),
        (["survie", "survival"], ["Survival"], null),
        (["construction", "construire", "batir", "building"], ["Building", "Base Building", "City Builder"], null),
        (["gestion", "management"], ["Management", "Resource Management", "Business"], null),
        (["factory", "factories", "usine", "usines", "automatisation", "chaine de production", "production line"], ["Automation"], null),
        (["simulation", "simu"], ["Simulation", "Simulator"], null),
        (["aventure", "adventure"], ["Adventure"], null),
        (["jeu de role", "role", "rpg"], ["RPG", "Role-playing (RPG)", "JRPG", "Action RPG"], null),
        (["fantastique", "fantasy", "medieval", "heroic fantasy"], ["Fantasy", "Medieval"], null),
        (["science fiction", "sf", "sci fi", "espace", "spatial", "space"], ["Sci-fi", "Science fiction", "Space"], null),
        (["retro", "pixel", "pixel art", "old school"], ["Retro", "Pixel Graphics", "Old School"], null),
        (["beau", "joli", "magnifique", "beautiful"], ["Beautiful", "Atmospheric"], null),
        (["ambiance", "atmosphere", "atmospheric"], ["Atmospheric"], null),
        (["rogue", "roguelike", "roguelite"], ["Roguelike", "Roguelite", "Action Roguelike"], null),
        (["carte", "cartes", "deck", "card"], ["Card Game", "Deckbuilding", "Card & Board Game"], null),
        (["roman visuel", "visual novel"], ["Visual Novel"], null),
        (["enquete", "mystere", "detective", "mystery"], ["Mystery", "Detective", "Investigation"], null),
        (["infiltration", "discretion", "stealth"], ["Stealth"], null),
        (["musique", "rythme", "music", "rhythm"], ["Music", "Rhythm"], null),
        (["guerre", "war"], ["War", "Warfare", "Military"], null),
        (["historique", "historical"], ["Historical"], null),
        (["emouvant", "emotion", "triste", "emotional", "sad"], ["Emotional", "Sad"], null),
        (["nerveux", "dynamique", "fast"], ["Fast-Paced", "Action"], null),
        (["famille", "enfant", "enfants", "family"], ["Family Friendly"], null),
    ];

    /// <summary>The words that say nothing of a game: "j'ai envie d'un jeu", "something with".</summary>
    private static readonly HashSet<string> Filler = new(StringComparer.Ordinal)
    {
        "a", "an", "the", "and", "or", "of", "with", "for", "to", "in", "on", "some", "something", "game", "games",
        "i", "me", "my", "want", "feel", "like", "play", "playing", "please", "very", "really", "bit", "more", "plus",
        "que", "qui", "je", "j", "ai", "veux", "voudrais", "envie", "de", "des", "du", "d", "la", "le", "les", "l",
        "un", "une", "et", "ou", "avec", "pour", "en", "quelque", "chose", "truc", "jeu", "jeux", "jouer", "sur",
        "plutot", "tres", "peu", "assez", "bien", "qu", "il", "y", "ait", "mais",
    };

    /// <summary>Reads a wish against the vocabulary of a library: its stores' tags by their English names, and its
    /// genres and themes. A genre or theme named like a tag is that tag, as in <see cref="NextGames.Rank"/>.</summary>
    /// <param name="text">The words, at most <see cref="MostCharacters"/>.</param>
    /// <param name="tagNames">The English name of each tag of the library, by key.</param>
    /// <param name="genres">The genres of the library's games, as the game database says them.</param>
    /// <param name="themes">Their themes, likewise.</param>
    public static Wish Read(
        string text,
        IReadOnlyDictionary<string, string> tagNames,
        IEnumerable<string> genres,
        IEnumerable<string> themes)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(text.Length, MostCharacters);

        var names = Names(tagNames, genres, themes);
        var vocabulary = new Dictionary<string, (List<TasteFeature> Features, GameLength? Length)>(StringComparer.Ordinal);
        foreach (var (name, features) in names)
        {
            vocabulary[name] = (features, null);
        }

        // The everyday words come after the library's names: "short" is a length, not Steam's tag of that name. A
        // word that is also a name of the library keeps that name's features beside its own: "combat" is Steam's
        // tag too.
        foreach (var (words, said, length) in Everyday)
        {
            List<TasteFeature> features =
            [
                .. said.Select(Key).Where(names.ContainsKey).SelectMany(key => names[key]).Distinct(),
            ];
            foreach (var word in words)
            {
                var key = Key(word);
                vocabulary[key] = length is null && names.TryGetValue(key, out var own)
                    ? ([.. features.Union(own)], null)
                    : (features, length);
            }
        }

        var tokens = Tokens(text);
        var understood = new List<WishTerm>();
        var unknown = new List<string>();
        var at = 0;
        while (at < tokens.Count)
        {
            var found = false;
            for (var count = Math.Min(LongestName, tokens.Count - at); count > 0 && !found; count--)
            {
                var key = string.Join(' ', tokens.Skip(at).Take(count).Select(token => token.Key));
                if (!vocabulary.TryGetValue(key, out var meaning))
                {
                    continue;
                }

                var words = string.Join(' ', tokens.Skip(at).Take(count).Select(token => token.Written));
                understood.Add(new WishTerm(words, meaning.Features, meaning.Length));
                at += count;
                found = true;
            }

            if (found)
            {
                continue;
            }

            if (!Filler.Contains(tokens[at].Plain))
            {
                unknown.Add(tokens[at].Written);
            }

            at++;
        }

        return new Wish(Merged(understood), [.. unknown.Distinct(StringComparer.OrdinalIgnoreCase)]);
    }

    /// <summary>How well a game answers a wish, from 0 to 1: for each term asked, the strength of the strongest
    /// of its features the game has (<see cref="NextGames"/>: a tag by its weight against the game's heaviest, a
    /// genre or a theme at <see cref="NextGames.GameDataStrength"/>), averaged over the terms. A wish that asks
    /// for no feature is answered by every game, at 1.</summary>
    /// <param name="strengths">The game's features and their strength.</param>
    /// <param name="wish">The wish.</param>
    /// <param name="answers">The feature that answered each term, the strongest first, with its part of the
    /// match.</param>
    public static double Match(
        IReadOnlyDictionary<TasteFeature, double> strengths, Wish wish, out IReadOnlyList<ReasonFeature> answers)
    {
        if (wish.Asked.Count == 0)
        {
            answers = [];
            return 1;
        }

        // A feature that answers several terms counts for each: a game tagged "Turn-Based Strategy" answers both
        // "strategy" and "turn based" in full.
        var found = new Dictionary<TasteFeature, double>();
        foreach (var term in wish.Asked)
        {
            var best = term.Features
                .Select(feature => (Feature: feature, Strength: strengths.GetValueOrDefault(feature)))
                .Where(each => each.Strength > 0)
                .OrderByDescending(each => each.Strength)
                .ThenBy(each => each.Feature.Key, StringComparer.Ordinal)
                .FirstOrDefault();
            if (best.Strength > 0)
            {
                found[best.Feature] = found.GetValueOrDefault(best.Feature) + best.Strength;
            }
        }

        var total = found.Values.Sum();
        answers =
        [
            .. found
                .OrderByDescending(each => each.Value)
                .ThenBy(each => each.Key.Key, StringComparer.Ordinal)
                .Take(NextGames.ReasonFeatures)
                .Select(each => new ReasonFeature(each.Key, each.Value / total)),
        ];
        return total / wish.Asked.Count;
    }

    /// <summary>The library's names, each under every key it may be written with: "Role-playing (RPG)" as itself,
    /// "role playing" and "rpg"; "Hack and slash/Beat 'em up" as each side too. A key written by several names
    /// asks for each of them. A genre or a theme is a tag only when named like it, as in
    /// <see cref="NextGames.Rank"/>.</summary>
    private static Dictionary<string, List<TasteFeature>> Names(
        IReadOnlyDictionary<string, string> tagNames, IEnumerable<string> genres, IEnumerable<string> themes)
    {
        var names = new Dictionary<string, List<TasteFeature>>(StringComparer.Ordinal);
        void Name(string written, TasteFeature feature)
        {
            if (!names.TryGetValue(written, out var features))
            {
                names[written] = features = [];
            }

            if (!features.Contains(feature))
            {
                features.Add(feature);
            }
        }

        var tags = new Dictionary<string, TasteFeature>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, name) in tagNames.OrderBy(tag => tag.Key, StringComparer.Ordinal))
        {
            var tag = new TasteFeature(TasteFeatureKind.StoreTag, key);
            tags.TryAdd(name.Trim(), tag);
            foreach (var written in Variants(name))
            {
                Name(written, tag);
            }
        }

        void Add(TasteFeatureKind kind, IEnumerable<string> words)
        {
            foreach (var word in words.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
            {
                var feature = tags.TryGetValue(word.Trim(), out var tag) ? tag : new TasteFeature(kind, word);
                foreach (var written in Variants(word))
                {
                    Name(written, feature);
                }
            }
        }

        Add(TasteFeatureKind.Genre, genres);
        Add(TasteFeatureKind.Theme, themes);
        names.Remove(string.Empty);
        return names;
    }

    private static IEnumerable<string> Variants(string name)
    {
        yield return Key(name);
        foreach (var side in name.Split('/'))
        {
            var open = side.IndexOf('(', StringComparison.Ordinal);
            if (open < 0)
            {
                yield return Key(side);
                continue;
            }

            yield return Key(side[..open]);
            var close = side.IndexOf(')', open);
            yield return Key(close > open ? side[(open + 1)..close] : side[(open + 1)..]);
        }
    }

    /// <summary>Terms that ask for the same thing, said twice or in two ways, are one; so are the same words said
    /// twice, even of nothing the library has.</summary>
    private static List<WishTerm> Merged(List<WishTerm> terms)
    {
        var merged = new List<WishTerm>();
        foreach (var term in terms)
        {
            var same = merged.FindIndex(each =>
                string.Equals(Key(each.Words), Key(term.Words), StringComparison.Ordinal)
                || (each.Length == term.Length
                && each.Features.Count == term.Features.Count
                && each.Features.All(term.Features.Contains)
                    && (term.Features.Count > 0 || term.Length is not null)));
            if (same < 0)
            {
                merged.Add(term);
            }
        }

        return merged;
    }

    private sealed record Token(string Written, string Plain, string Key);

    /// <summary>The words of a text: each as written, plain (lower case, no accent) and as a key.</summary>
    private static List<Token> Tokens(string text)
    {
        var tokens = new List<Token>();
        var written = new StringBuilder();
        void End()
        {
            if (written.Length > 0)
            {
                var word = written.ToString();
                var plain = Plain(word);
                if (plain.Length > 0)
                {
                    tokens.Add(new Token(word, plain, Stem(plain)));
                }

                written.Clear();
            }
        }

        foreach (var character in text)
        {
            if (char.IsLetterOrDigit(character) || char.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark)
            {
                written.Append(character);
            }
            else
            {
                End();
            }
        }

        End();
        return tokens;
    }

    /// <summary>How a run of words is looked up: plain, each word stemmed, joined by a space.</summary>
    internal static string Key(string text) =>
        string.Join(' ', Tokens(text).Select(token => token.Key));

    private static string Plain(string word)
    {
        var plain = new StringBuilder();
        foreach (var character in word.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark)
            {
                plain.Append(char.ToLowerInvariant(character));
            }
        }

        return plain.ToString();
    }

    /// <summary>A word without its plural's s, so "puzzles" is "puzzle"; short words and "-ss" are left.</summary>
    private static string Stem(string plain) =>
        plain.Length > 3 && plain.EndsWith('s') && !plain.EndsWith("ss", StringComparison.Ordinal) ? plain[..^1] : plain;
}

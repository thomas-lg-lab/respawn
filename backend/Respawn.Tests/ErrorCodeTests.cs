using System.Reflection;
using System.Text.RegularExpressions;
using Respawn.SharedKernel;

namespace Respawn.Tests;

/// <summary>The README's table of error codes says what the API answers: a client is written from it.</summary>
public sealed partial class ErrorCodeTests
{
    [Fact]
    public void The_readme_lists_every_code_the_api_declares_and_no_other()
    {
        var declared = Declared().Select(error => (error.Status, error.Code)).ToHashSet();
        var listed = Listed().ToHashSet();

        Assert.True(
            declared.SetEquals(listed),
            "The README's table of error codes and the codes the API declares differ."
            + $" Not in the README: {Describe(declared.Except(listed))}."
            + $" In the README only: {Describe(listed.Except(declared))}.");
    }

    [Fact]
    public void A_code_keeps_its_meaning_whatever_answers_it()
    {
        // The same code may come with several statuses only when it says nothing more than the status.
        var spread = Declared()
            .Where(error => error.Code != "http_error")
            .GroupBy(error => error.Code)
            .Where(code => code.Select(error => error.Status).Distinct().Count() > 1)
            .Select(code => code.Key);
        Assert.Empty(spread);
    }

    /// <summary>Every refusal declared by the host and the modules: the static fields of type
    /// <see cref="ApiError"/>, or lists of them, of every assembly of the app.</summary>
    private static List<ApiError> Declared()
    {
        const BindingFlags statics = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        var errors = new List<ApiError>();
        foreach (var field in AppAssemblies().SelectMany(assembly => assembly.GetTypes()).SelectMany(type => type.GetFields(statics)))
        {
            if (field.FieldType == typeof(ApiError))
            {
                errors.Add((ApiError)field.GetValue(null)!);
            }
            else if (typeof(IEnumerable<ApiError>).IsAssignableFrom(field.FieldType))
            {
                errors.AddRange((IEnumerable<ApiError>)field.GetValue(null)!);
            }
        }

        Assert.NotEmpty(errors);
        return errors;
    }

    /// <summary>The host and every assembly of the app it references, however deep.</summary>
    private static IEnumerable<Assembly> AppAssemblies()
    {
        var seen = new Dictionary<string, Assembly>(StringComparer.Ordinal);
        var queue = new Queue<Assembly>([typeof(Program).Assembly]);
        while (queue.TryDequeue(out var assembly))
        {
            if (!seen.TryAdd(assembly.GetName().Name!, assembly))
            {
                continue;
            }

            foreach (var reference in assembly.GetReferencedAssemblies().Where(reference => reference.Name!.StartsWith("Respawn.", StringComparison.Ordinal)))
            {
                queue.Enqueue(Assembly.Load(reference));
            }
        }

        return seen.Values;
    }

    /// <summary>Each status and code of the README's table, a row of which may give several statuses
    /// ("405, 408").</summary>
    private static IEnumerable<(int Status, string Code)> Listed()
    {
        var readme = File.ReadAllLines(Path.Combine(Root(), "README.md"));
        var header = Array.IndexOf(readme, "| Status | Codes |");
        Assert.True(header >= 0, "The README has no table of error codes.");
        var rows = readme.Skip(header + 2).TakeWhile(line => line.StartsWith('|')).ToList();
        Assert.NotEmpty(rows);
        foreach (var row in rows)
        {
            var cells = row.Trim('|').Split('|');
            var codes = Code().Matches(cells[1]).Select(match => match.Groups[1].Value).ToList();
            Assert.NotEmpty(codes);
            foreach (var status in cells[0].Split(',').Select(status => int.Parse(status.Trim(), System.Globalization.CultureInfo.InvariantCulture)))
            {
                foreach (var code in codes)
                {
                    yield return (status, code);
                }
            }
        }
    }

    private static string Describe(IEnumerable<(int Status, string Code)> pairs) =>
        pairs.Any() ? string.Join(", ", pairs.OrderBy(pair => pair.Status).ThenBy(pair => pair.Code, StringComparer.Ordinal).Select(pair => $"{pair.Status} {pair.Code}")) : "none";

    /// <summary>The checkout the tests run in: the folder that holds the solution and the README.</summary>
    private static string Root()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "Respawn.slnx")))
            {
                return folder.FullName;
            }
        }

        throw new InvalidOperationException("the tests do not run inside a checkout: Respawn.slnx was not found");
    }

    [GeneratedRegex("`([a-z_]+)`")]
    private static partial Regex Code();
}

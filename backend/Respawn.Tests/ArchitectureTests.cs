using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NetArchTest.Rules;
using Npgsql;
using Respawn.Persistence;
using Respawn.SharedKernel;
using Respawn.Tests.Support;
using Respawn.Testing;

namespace Respawn.Tests;

/// <summary>
/// The dependency rules of the solution, read from the compiled assemblies, the project files and the sources.
///
/// The app is split by responsibility: each module is hexagonal (a core with its ports, outbound
/// adapters, an inbound adapter), modules only meet through the shared kernel, and the host is the one
/// project that knows them all. A new module adds one line to <see cref="Modules"/>.
/// </summary>
public sealed class ArchitectureTests
{
    private const string Host = "Respawn.Host";

    /// <summary>What a core must not know about: frameworks and drivers.</summary>
    private static readonly string[] Technical =
    [
        "Microsoft.AspNetCore",
        "Microsoft.EntityFrameworkCore",
        "Microsoft.Extensions",
        "Microsoft.IdentityModel",
        "Npgsql",
        "Sodium",
    ];

    private static readonly AppModule[] Modules =
    [
        new(
            "Respawn.Accounts",
            "accounts",
            typeof(Accounts.Services.AccountService).Assembly,
            typeof(Accounts.Infrastructure.DependencyInjection).Assembly,
            typeof(Accounts.Api.AccountsApi).Assembly,
            typeof(Accounts.Contracts.IShares).Assembly,
            []),
        new(
            "Respawn.Games",
            "games",
            typeof(Games.Services.LibraryService).Assembly,
            typeof(Games.Infrastructure.DependencyInjection).Assembly,
            typeof(Games.Api.LibraryController).Assembly,
            null,
            [typeof(Games.Steam.SteamOptions).Assembly, typeof(Games.Igdb.IgdbOptions).Assembly]),
    ];

    private static readonly Assembly Kernel = typeof(ErrorResponse).Assembly;
    private static readonly Assembly Persistence = typeof(DatabaseOptions).Assembly;
    private static readonly Assembly Composition = typeof(Program).Assembly;

    private static string[] ModuleNames => [.. Modules.Select(module => module.Name)];

    [Fact]
    public void A_core_knows_no_framework_and_none_of_its_adapters()
    {
        foreach (var module in Modules)
        {
            Allowed(module.Core, [.. Technical, module.Name + ".Infrastructure", module.Name + ".Api", .. module.ConnectorNames, Host]);
        }
    }

    [Fact]
    public void An_inbound_adapter_knows_the_core_and_not_how_it_is_stored()
    {
        foreach (var module in Modules)
        {
            Allowed(module.Inbound, [module.Name + ".Infrastructure", .. module.ConnectorNames, "Microsoft.EntityFrameworkCore", "Npgsql", "Sodium", Host]);
        }
    }

    [Fact]
    public void An_outbound_adapter_knows_the_core_and_not_how_it_is_served()
    {
        foreach (var module in Modules)
        {
            Allowed(module.Outbound, [module.Name + ".Api", .. module.ConnectorNames, "Microsoft.AspNetCore.Mvc", "Microsoft.AspNetCore.Http", Host]);
        }
    }

    [Fact]
    public void A_connector_knows_the_core_and_nothing_else_of_the_app()
    {
        // An adapter to an outside source, in a project of its own: it could leave the repository
        // with the core's ports, so it knows neither the database nor how the app is served.
        foreach (var module in Modules)
        {
            foreach (var connector in module.Connectors)
            {
                string[] siblings = [.. module.ConnectorNames.Where(name => name != connector.GetName().Name)];
                Allowed(
                    connector,
                    [module.Name + ".Infrastructure", module.Name + ".Api", .. siblings, "Microsoft.AspNetCore", "Microsoft.EntityFrameworkCore", "Npgsql", Host]);
            }
        }
    }

    [Fact]
    public void A_module_knows_no_other_module_but_through_its_contract()
    {
        // Not even another module's core: a module that needs another asks through the contract that one
        // made for it (Respawn.Accounts.Contracts), from its core only. Read from what each assembly was
        // compiled against, which says exactly which project a type came from: a namespace would take the
        // contract for the module it belongs to.
        foreach (var module in Modules)
        {
            var others = Modules.Where(other => other != module).ToArray();
            string[] contracts = [.. others.Where(other => other.Contract is not null).Select(other => other.Contract!.GetName().Name!)];
            foreach (var assembly in module.Assemblies)
            {
                var allowed = assembly == module.Core ? contracts : [];
                Assert.All(
                    References(assembly).Where(reference => others.Any(other => Belongs(reference, other.Name))),
                    reference => Assert.True(
                        allowed.Contains(reference),
                        $"{assembly.GetName().Name} references {reference}: a module meets another through that one's contract, from its core"));
            }
        }
    }

    [Fact]
    public void A_contract_knows_no_framework_and_nothing_of_its_module()
    {
        foreach (var contract in Modules.Where(module => module.Contract is not null).Select(module => module.Contract!))
        {
            Allowed(contract, Technical);
            Assert.Empty(References(contract));
        }
    }

    [Fact]
    public void The_shared_kernel_knows_no_module_and_no_framework() =>
        Allowed(Kernel, [.. Technical, .. ModuleNames, Host]);

    [Fact]
    public void The_host_composes_and_holds_no_database_driver() =>
        Allowed(Composition, ["Npgsql", "Microsoft.EntityFrameworkCore", "Sodium", "Microsoft.IdentityModel"]);

    [Fact]
    public void Every_project_the_host_brings_is_one_these_rules_know()
    {
        // A project added to the host and not listed here would be checked by nothing: a connector
        // that reads the database, for one.
        string[] known = [.. Modules.SelectMany(module => module.Assemblies).Append(Kernel).Append(Persistence).Select(assembly => assembly.GetName().Name!)];
        Assert.Empty(References(Composition).Except(known));
    }

    [Fact]
    public void The_database_connection_knows_no_module_and_not_how_it_is_served() =>
        Allowed(Persistence, [.. ModuleNames, "Microsoft.AspNetCore", "Microsoft.EntityFrameworkCore", Host]);

    [Fact]
    public void The_projects_reference_each_other_as_the_rules_say()
    {
        // The same rules on the project files, so that a reference nothing uses yet is caught too: an
        // assembly keeps only the references its code uses.
        Assert.Empty(ProjectReferences(Kernel));
        Assert.Equal(["Respawn.SharedKernel"], ProjectReferences(Persistence));
        foreach (var module in Modules)
        {
            string[] contracts = [.. Modules.Where(other => other != module && other.Contract is not null).Select(other => other.Contract!.GetName().Name!)];
            Assert.All(ProjectReferences(module.Core), reference => Assert.Contains(reference, contracts));
            Assert.Equal([module.Name, "Respawn.SharedKernel"], ProjectReferences(module.Inbound));
            // The module's own contract is implemented with the rest of what it keeps.
            Assert.Equal(
                module.Contract is { } own ? [module.Name, own.GetName().Name!, "Respawn.SharedKernel"] : [module.Name, "Respawn.SharedKernel"],
                ProjectReferences(module.Outbound));
            Assert.All(module.Connectors, connector => Assert.Equal([module.Name], ProjectReferences(connector)));
            if (module.Contract is { } contract)
            {
                Assert.Empty(ProjectReferences(contract));
            }
        }
    }

    [Fact]
    public void A_core_and_the_shared_kernel_bring_no_package()
    {
        // Not a list of what is refused, which a new library would not be on: nothing but the
        // runtime's own assemblies, and the contracts of the modules, themselves held to this rule.
        var contracts = Modules.Where(module => module.Contract is not null).Select(module => module.Contract!.GetName().Name!).ToHashSet();
        foreach (var assembly in Modules.Select(module => module.Core).Concat(Modules.Where(module => module.Contract is not null).Select(module => module.Contract!)).Append(Kernel))
        {
            Assert.All(
                assembly.GetReferencedAssemblies().Select(reference => reference.Name!),
                name => Assert.True(
                    contracts.Contains(name) || File.Exists(Path.Combine(Path.GetDirectoryName(typeof(object).Assembly.Location)!, name + ".dll")),
                    $"{assembly.GetName().Name} references {name}: a core and the shared kernel bring no package"));
        }
    }

    [Fact]
    public void A_module_has_one_database_context()
    {
        foreach (var module in Modules)
        {
            Assert.Single(module.Outbound.GetTypes(), IsDatabaseContext);
            Assert.DoesNotContain(module.Assemblies.Except([module.Outbound]).SelectMany(assembly => assembly.GetTypes()), IsDatabaseContext);
        }

        Assert.DoesNotContain(new[] { Kernel, Persistence, Composition }.SelectMany(assembly => assembly.GetTypes()), IsDatabaseContext);
    }

    [Fact]
    public void Every_project_of_the_solution_is_known_here_and_none_is_empty()
    {
        // A project the host does not bring (one only a test references, say) would be checked by
        // nothing; and a project with no type is a layer made before it had something to hold.
        Assembly[] known = [.. Modules.SelectMany(module => module.Assemblies), Kernel, Persistence, Composition];
        var names = known.Select(assembly => assembly.GetName().Name!).ToArray();

        var projects = SolutionProjects()
            .Select(project => project.Name)
            .Where(name => !name.EndsWith(".Tests", StringComparison.Ordinal) && name != "Respawn.Testing")
            .ToArray();

        Assert.NotEmpty(projects);
        Assert.Empty(projects.Except(names));
        Assert.All(known, assembly => Assert.Contains(
            assembly.GetTypes(),
            type => !type.IsDefined(typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute), false)));
    }

    [Fact]
    public void A_test_project_references_its_module_and_the_test_support()
    {
        // A module's tests reference their module and what every test project shares; that support, the
        // host. Read from the project files rather than the assemblies: a reference nothing uses yet is
        // caught too. The host's tests, which check the solution as a whole, may reference anything.
        var root = Checkout.Root();
        var solution = File.ReadAllText(Path.Combine(root, "Respawn.slnx"));
        var tests = System.Text.RegularExpressions.Regex.Matches(solution, @"Path=""([^""]*\.Tests\.csproj)""")
            .Select(match => match.Groups[1].Value)
            .Where(path => !path.EndsWith("/Respawn.Tests.csproj", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal);
        Assert.Equal(
            Modules.Select(module => $"backend/Modules/{module.Name["Respawn.".Length..]}/{module.Name}.Tests/{module.Name}.Tests.csproj").Order(StringComparer.Ordinal),
            tests);

        foreach (var module in Modules)
        {
            var project = Path.Combine(root, "backend", "Modules", module.Name["Respawn.".Length..], module.Name + ".Tests", module.Name + ".Tests.csproj");
            Assert.All(ProjectReferences(project), reference => Assert.True(
                reference == "Respawn.Testing" || reference == module.Name || reference.StartsWith(module.Name + ".", StringComparison.Ordinal),
                $"{module.Name}.Tests references {reference}: a module's tests reference their module and the test support"));
        }

        Assert.Equal(["Respawn.Host"], ProjectReferences(Path.Combine(root, "backend", "Respawn.Testing", "Respawn.Testing.csproj")));
    }

    [Fact]
    public async Task A_module_keeps_its_tables_in_its_own_schema()
    {
        // Read from the database the migrations made: every module has its schema, with its own
        // migration history, and no table points into another module's.
        await using var app = await TestApp.StartAsync();
        using var connection = TestDatabase.Open(TestDatabase.Url);

        var schemas = Rows(connection, "SELECT DISTINCT table_schema FROM information_schema.tables WHERE table_schema NOT IN ('pg_catalog', 'information_schema', 'public')");
        Assert.Equal(Modules.Select(module => module.Schema).Order(), schemas.Order());
        Assert.Equal(
            Modules.Select(module => module.Schema).Order(),
            Rows(connection, "SELECT table_schema FROM information_schema.tables WHERE table_name = '__EFMigrationsHistory'").Order());
        Assert.Empty(Rows(connection, "SELECT table_name FROM information_schema.tables WHERE table_schema = 'public'"));

        // And by the model each module wrote: a table mapped into another module's schema would be
        // in none of the answers above.
        await using var scope = app.Services.CreateAsyncScope();
        foreach (var module in Modules)
        {
            var context = (DbContext)scope.ServiceProvider.GetRequiredService(Assert.Single(module.Outbound.GetTypes(), IsDatabaseContext));
            Assert.All(context.Model.GetEntityTypes(), entity => Assert.Equal(module.Schema, entity.GetSchema()));
        }

        Assert.Empty(Rows(
            connection,
            """
            SELECT c.conname
            FROM pg_constraint c
            JOIN pg_class here ON here.oid = c.conrelid
            JOIN pg_class there ON there.oid = c.confrelid
            WHERE c.contype = 'f' AND here.relnamespace <> there.relnamespace
            """));
    }

    [Fact]
    public void A_module_queries_no_other_module_s_tables()
    {
        // What each module maps is checked by A_module_keeps_its_tables_in_its_own_schema; this is what it writes by
        // hand, raw SQL included. A table is a snake_case or upper-case name behind its schema, which no C# member
        // is: `accounts.users` and `ACCOUNTS.USERS` are queries, `accounts.Count` a variable. A name after a `.` or
        // a `/`, or followed by one (`Respawn.Accounts`, `https://accounts.example.com`), is no table.
        const string Quote = @"(?:""""|\\?"")?";
        var root = Checkout.Root();
        foreach (var module in Modules)
        {
            var others = string.Join('|', Modules.Where(other => other != module).Select(other => other.Schema));
            var table = new System.Text.RegularExpressions.Regex(
                $@"(?<![\w./]){Quote}(?i:{others}){Quote}\.{Quote}(?:[a-z_][a-z0-9_]*|[A-Z_][A-Z0-9_]*)(?![\w.])");
            var directory = Path.Combine(root, "backend", "Modules", module.Name["Respawn.".Length..]);
            string[] sources =
            [
                .. Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories)
                    .Where(file => !Path.GetRelativePath(directory, file).Split(Path.DirectorySeparatorChar)
                        .Any(part => part is "bin" or "obj" || part == module.Name + ".Tests")),
            ];
            Assert.NotEmpty(sources);
            Assert.All(sources, file =>
            {
                var found = table.Match(File.ReadAllText(file));
                Assert.False(found.Success, $"{Path.GetRelativePath(root, file)} names {found.Value}: a module asks another through its contract, never its tables");
            });
        }
    }

    private static void Allowed(Assembly assembly, string[] forbidden)
    {
        var result = Types.InAssembly(assembly).ShouldNot().HaveDependencyOnAny(forbidden).GetResult();
        Assert.True(
            result.IsSuccessful,
            $"{assembly.GetName().Name} must not depend on these: {string.Join(", ", result.FailingTypeNames ?? [])}");
    }

    private static bool IsDatabaseContext(Type type)
    {
        for (var parent = type.BaseType; parent is not null; parent = parent.BaseType)
        {
            if (parent.FullName == "Microsoft.EntityFrameworkCore.DbContext")
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether an assembly is one of the module's: its name, or a name under it.</summary>
    private static bool Belongs(string assembly, string module) =>
        assembly == module || assembly.StartsWith(module + ".", StringComparison.Ordinal);

    /// <summary>The projects a project file references, by name.</summary>
    private static string[] ProjectReferences(string project) =>
    [
        .. System.Xml.Linq.XDocument.Load(project).Descendants("ProjectReference")
            .Select(reference => Path.GetFileNameWithoutExtension(reference.Attribute("Include")!.Value.Replace('\\', '/'))),
    ];

    /// <summary>The projects an assembly's project file references, by name, found through the solution.</summary>
    private static string[] ProjectReferences(Assembly assembly)
    {
        var name = assembly.GetName().Name!;
        var project = SolutionProjects().SingleOrDefault(project => project.Name == name);
        Assert.True(project.Path is not null, $"{name} is not a project of the solution");
        return [.. ProjectReferences(project.Path).Order(StringComparer.Ordinal)];
    }

    /// <summary>The checks find a project from its assembly's name: a project that names its assembly
    /// otherwise is refused here rather than missed.</summary>
    private static (string Name, string Path)[] SolutionProjects()
    {
        var root = Checkout.Root();
        var projects = System.Xml.Linq.XDocument.Load(Path.Combine(root, "Respawn.slnx")).Descendants("Project")
            .Select(project => Path.Combine(root, project.Attribute("Path")!.Value.Replace('\\', '/')))
            .Select(path => (Name: Path.GetFileNameWithoutExtension(path), Path: path))
            .ToArray();
        Assert.All(projects, project => Assert.Empty(System.Xml.Linq.XDocument.Load(project.Path).Descendants("AssemblyName")));
        return projects;
    }

    private static string[] References(Assembly assembly) =>
        [.. assembly.GetReferencedAssemblies()
            .Select(reference => reference.Name!)
            .Where(name => name.StartsWith("Respawn.", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)];

    private static List<string> Rows(NpgsqlConnection connection, string query)
    {
        using var command = connection.CreateCommand();
        command.CommandText = query;
        using var reader = command.ExecuteReader();
        var rows = new List<string>();
        while (reader.Read())
        {
            rows.Add(reader.GetString(0));
        }

        return rows;
    }

    /// <summary>A module: its name, which its assemblies' names start with, its PostgreSQL schema, its
    /// three assemblies, the contract other modules may ask it through (none while nothing asks), and its
    /// connectors to outside sources.</summary>
    private sealed record AppModule(
        string Name, string Schema, Assembly Core, Assembly Outbound, Assembly Inbound, Assembly? Contract, Assembly[] Connectors)
    {
        public Assembly[] Assemblies => Contract is null ? [Core, Outbound, Inbound, .. Connectors] : [Core, Outbound, Inbound, Contract, .. Connectors];

        public string[] ConnectorNames => [.. Connectors.Select(connector => connector.GetName().Name!)];
    }
}

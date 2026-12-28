using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace HeadscaleGui.Auth;

/// <summary>
/// Commands run by root on the server (the installer uses them too): <c>migrate</c>, <c>create-admin</c>, <c>set-password</c>, <c>reset-2fa</c>.
/// `migrate` connects as the schema owner (run as the postgres system user); the others connect as the service role, so run them as the headscale-gui system user (the installer ships a wrapper). The password is read from stdin, never from arguments.
/// </summary>
public static class AdminCommands
{
    public static readonly string[] Names = ["migrate", "create-admin", "set-password", "reset-2fa", "enable-user", "list-users", "emergency-codes"];

    public static async Task<int> RunAsync(string[] args, IConfiguration settings)
    {
        Trace("início");
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(settings);
        services.AddDataProtection().AddKeyManagementOptions(options => options.XmlRepository = new HeadscaleGui.Headscale.LocalKeyRepository());
        services.AddPanelIdentity(PanelDatabase.ConnectionString(settings, owner: args[0] == "migrate"));
        await using var provider = services.BuildServiceProvider();
        Trace("provedor criado");
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PanelDbContext>();
        Trace("db resolvido");
        var users = scope.ServiceProvider.GetRequiredService<UserManager<PanelUser>>();
        Trace("usuários resolvidos");
        var options = Parse(args[1..]);
        try
        {
            switch (args[0])
            {
                case "migrate":
                    await Migrate(db, scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>(), settings);
                    Console.WriteLine("Banco do painel atualizado.");
                    return 0;
                case "create-admin":
                    return await CreateUser(users, options, PanelRoles.Administrator, Console.In.ReadLine());
                case "set-password":
                    return await SetPassword(users, options, Console.In.ReadLine());
                case "emergency-codes":
                    return await EmergencyCodes(users, options);
                case "reset-2fa":
                    return await Reset2Fa(users, options);
                case "enable-user":
                    return await Enable(users, options);
                case "list-users":
                    foreach (var user in await users.Users.OrderBy(u => u.UserName).ToListAsync())
                    {
                        Console.WriteLine($"{user.UserName}\t{string.Join(',', await users.GetRolesAsync(user))}\t{(user.Disabled ? "desativado" : "ativo")}\t{(user.TwoFactorEnabled ? "2FA" : "sem 2FA")}");
                    }
                    return 0;
            }
        }
        catch (Exception exception) when (exception is Npgsql.NpgsqlException or InvalidOperationException or DbUpdateException)
        {
            Console.Error.WriteLine($"Erro: {exception.Message}");
            return 1;
        }
        return 2;
    }

    public static async Task Migrate(PanelDbContext db, RoleManager<IdentityRole<Guid>> roles, IConfiguration settings)
    {
        Trace("migrando");
        await db.Database.MigrateAsync();
        Trace("migrado");
        foreach (var role in PanelRoles.All.Where(r => !roles.RoleExistsAsync(r).GetAwaiter().GetResult()))
        {
            await roles.CreateAsync(new IdentityRole<Guid>(role) { NormalizedName = role.ToUpperInvariant() });
        }
        // The service runs with a role that can read and write rows but cannot change the schema.
        var app = settings["Panel:Database:Role"] ?? PanelDatabase.AppRole;
        var quoted = "\"" + app.Replace("\"", "\"\"") + "\"";
        await db.Database.ExecuteSqlRawAsync($"""
            GRANT USAGE ON SCHEMA public TO {quoted};
            GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA public TO {quoted};
            ALTER DEFAULT PRIVILEGES IN SCHEMA public GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO {quoted};
            """);
    }

    public static async Task<int> CreateUser(UserManager<PanelUser> users, Dictionary<string, string> options, string role, string? password)
    {
        var name = options.GetValueOrDefault("user");
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrEmpty(password))
        {
            Console.Error.WriteLine("Use: create-admin --user NOME [--name \"Nome completo\"], com a senha na entrada padrão.");
            return 2;
        }
        var user = new PanelUser { UserName = name.Trim(), DisplayName = options.GetValueOrDefault("name") ?? name.Trim(), Source = PanelUserSource.Local };
        var created = await users.CreateAsync(user, password);
        if (!created.Succeeded)
        {
            Console.Error.WriteLine("Erro: " + string.Join(" ", created.Errors.Select(e => e.Description)));
            return 1;
        }
        await users.AddToRoleAsync(user, role);
        Console.WriteLine($"Usuário {user.UserName} criado como {role}. O segundo fator será cadastrado no primeiro login.");
        return 0;
    }

    private static async Task<int> SetPassword(UserManager<PanelUser> users, Dictionary<string, string> options, string? password)
    {
        if (await Find(users, options) is not { } user || string.IsNullOrEmpty(password)) return 2;
        var token = await users.GeneratePasswordResetTokenAsync(user);
        var result = await users.ResetPasswordAsync(user, token, password);
        if (!result.Succeeded)
        {
            Console.Error.WriteLine("Erro: " + string.Join(" ", result.Errors.Select(e => e.Description)));
            return 1;
        }
        await users.ResetAccessFailedCountAsync(user);
        Console.WriteLine("Senha alterada. As sessões abertas deste usuário foram encerradas.");
        return 0;
    }

    private static async Task<int> Reset2Fa(UserManager<PanelUser> users, Dictionary<string, string> options)
    {
        if (await Find(users, options) is not { } user) return 2;
        await ResetSecondFactor(users, user);
        Console.WriteLine("Segundo fator removido. O usuário cadastra outro no próximo login.");
        return 0;
    }

    public static async Task ResetSecondFactor(UserManager<PanelUser> users, PanelUser user)
    {
        await users.SetTwoFactorEnabledAsync(user, false);
        await users.ResetAuthenticatorKeyAsync(user);
        await users.RemoveAuthenticationTokenAsync(user, "[AspNetUserStore]", "RecoveryCodes");
        await users.ResetAccessFailedCountAsync(user);
        await users.SetLockoutEndDateAsync(user, null);
        await users.UpdateSecurityStampAsync(user);
    }

    /// <summary>Generates fresh single-use recovery codes and prints them (one per line) for the installer to vault.</summary>
    private static async Task<int> EmergencyCodes(UserManager<PanelUser> users, Dictionary<string, string> options)
    {
        if (await Find(users, options) is not { } user) return 2;
        foreach (var code in await users.GenerateNewTwoFactorRecoveryCodesAsync(user, 10) ?? [])
        {
            Console.WriteLine(code);
        }
        return 0;
    }

    private static async Task<int> Enable(UserManager<PanelUser> users, Dictionary<string, string> options)
    {
        if (await Find(users, options) is not { } user) return 2;
        user.Disabled = false;
        await users.UpdateAsync(user);
        await users.SetLockoutEndDateAsync(user, null);
        Console.WriteLine("Usuário ativado.");
        return 0;
    }

    private static async Task<PanelUser?> Find(UserManager<PanelUser> users, Dictionary<string, string> options)
    {
        var user = options.TryGetValue("user", out var name) ? await users.FindByNameAsync(name) : null;
        if (user is null) Console.Error.WriteLine("Usuário não encontrado. Informe --user NOME.");
        return user;
    }

    private static void Trace(string text)
    {
        if (Environment.GetEnvironmentVariable("PANEL__TRACE") == "1") Console.Error.WriteLine("[trace] " + text);
    }

    private static Dictionary<string, string> Parse(string[] args)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i + 1 < args.Length; i++)
        {
            if (args[i].StartsWith("--", StringComparison.Ordinal)) result[args[i][2..]] = args[i + 1];
        }
        return result;
    }
}

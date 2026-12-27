using System.Text;
using HemoCluster.Domain.Users;
using HemoCluster.Infrastructure.Users;

namespace HemoCluster.Api.Auth;

/// <summary>Manages users from the terminal. The first admin comes from here, because everyone who registers is a viewer.</summary>
internal static class UserCommands
{
    public const int MaxUsernameLength = 128;

    private const string Usage = """
        set-user <name> <Viewer|Reviewer|Admin>   creates a user, or changes the password and role
        disable-user <name>                       ends all sessions and blocks the login
        """;

    public static bool Handles(string[] args) => args is ["set-user" or "disable-user", ..];

    public static async Task<int> RunAsync(IServiceProvider services, string[] args)
    {
        await using var scope = services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserStore>();

        switch (args)
        {
            case ["set-user", var name, var roleName]
                when IsValidUsername(name) && Enum.GetNames<UserRole>().Contains(roleName, StringComparer.OrdinalIgnoreCase):
                var role = Enum.Parse<UserRole>(roleName, ignoreCase: true);
                var password = ReadPassword("Password: ");
                if (password.Length is < Passwords.MinLength or > Passwords.MaxLength)
                {
                    return Fail($"The password needs {Passwords.MinLength} to {Passwords.MaxLength} characters.");
                }

                if (!Console.IsInputRedirected && ReadPassword("Repeat password: ") != password)
                {
                    return Fail("The passwords are different. Nothing was saved.");
                }

                await users.SetAsync(name, Passwords.Hash(password), role, CancellationToken.None);
                Console.WriteLine($"Saved {name} as {role}.");
                return 0;

            case ["disable-user", var name]:
                if (!await users.DisableAsync(name, CancellationToken.None))
                {
                    return Fail($"There is no user called {name}.");
                }

                Console.WriteLine($"Disabled {name}.");
                return 0;

            default:
                return Fail(Usage);
        }
    }

    public static bool IsValidUsername(string name) =>
        name.Trim() == name && name.Length is >= 2 and <= MaxUsernameLength && !name.Any(char.IsControl);

    private static int Fail(string message)
    {
        Console.Error.WriteLine(message);
        return 1;
    }

    private static string ReadPassword(string prompt)
    {
        if (Console.IsInputRedirected)
        {
            return Console.ReadLine() ?? "";
        }

        Console.Write(prompt);
        var password = new StringBuilder();
        while (Console.ReadKey(intercept: true) is { Key: not ConsoleKey.Enter } key)
        {
            if (key.Key == ConsoleKey.Backspace)
            {
                password.Length = Math.Max(0, password.Length - 1);
            }
            else if (!char.IsControl(key.KeyChar))
            {
                password.Append(key.KeyChar);
            }
        }

        Console.WriteLine();
        return password.ToString();
    }
}

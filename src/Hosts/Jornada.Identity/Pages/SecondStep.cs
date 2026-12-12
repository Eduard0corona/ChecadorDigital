using Jornada.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;

namespace Jornada.Identity.Pages;

/// <summary>The page of the second factor of an account: its passkey when it has one (phishing-resistant), else the code of its authenticator app.</summary>
internal static class SecondStep
{
    public static async Task<string> PageForAsync(UserManager<JornadaUser> users, JornadaUser user) =>
        (await users.GetPasskeysAsync(user).ConfigureAwait(false)).Count > 0 ? "./LoginWithPasskey" : "./LoginWith2fa";
}

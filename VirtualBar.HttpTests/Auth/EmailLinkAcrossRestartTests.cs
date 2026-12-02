using System.Net;
using VirtualBar.HttpTests.Support;

namespace VirtualBar.HttpTests.Auth;

/// <summary>
/// The links in the confirmation and reset emails keep working after a restart or a deploy, and on another instance
/// (#187). Identity signs their tokens with the Data Protection keys; two containers on one database stand for the app
/// before and after a restart, each with a user profile of its own as a container has.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class EmailLinkAcrossRestartTests(ApiHosts hosts)
{
    [SqlServerFact]
    public async Task ConfirmEmail_WhenAnotherContainerSentTheLink_LetsTheAccountLogIn()
    {
        var before = hosts.Container;
        var after = hosts.OtherContainer.CreateClient();
        var email = AuthApi.NewEmail("confirm-after-restart");
        await before.CreateClient().RegisterAsync(email);
        var (linkEmail, token) = PickupMailbox.ConfirmationLink(Assert.Single(before.Mailbox.To(email)));

        var confirmed = await after.ConfirmEmailAsync(linkEmail, token);

        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
        await AuthApi.AssertTokenIssuedAsync(await after.LoginAsync(email));
    }

    [SqlServerFact]
    public async Task ResetPassword_WhenAnotherContainerSentTheLink_SetsTheNewPassword()
    {
        var before = hosts.Container;
        var beforeClient = before.CreateClient();
        var after = hosts.OtherContainer.CreateClient();
        var email = AuthApi.NewEmail("reset-after-restart");
        await beforeClient.RegisterAsync(email);
        var (confirmEmail, confirmToken) = PickupMailbox.ConfirmationLink(Assert.Single(before.Mailbox.To(email)));
        Assert.Equal(HttpStatusCode.OK, (await beforeClient.ConfirmEmailAsync(confirmEmail, confirmToken)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await beforeClient.ForgotPasswordAsync(email)).StatusCode);
        var (linkEmail, token) = PickupMailbox.ResetLink(before.Mailbox.To(email)[^1]);
        const string newPassword = "Restarted-Passw0rd";

        var reset = await after.ResetPasswordAsync(linkEmail, token, newPassword);

        Assert.Equal(HttpStatusCode.OK, reset.StatusCode);
        await AuthApi.AssertTokenIssuedAsync(await after.LoginAsync(email, newPassword));
    }
}

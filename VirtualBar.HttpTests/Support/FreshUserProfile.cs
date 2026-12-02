using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace VirtualBar.HttpTests.Support;

/// <summary>
/// Gives a host a user profile of its own, empty at start, as a container has (#187). Data Protection keeps its keys in
/// the user profile unless the app says otherwise, and every host of a test run shares this machine's profile, so two
/// hosts would share their keys where two containers never do. When the keys go to the profile (a
/// <see cref="FileSystemXmlRepository"/>), they go to <see cref="Folder"/> instead; a store the app chose itself stays.
/// </summary>
internal sealed class FreshUserProfile : IPostConfigureOptions<KeyManagementOptions>
{
    public string Folder { get; } = Path.Combine(
        Path.GetTempPath(), "virtualbar-httptests", $"profile-{Guid.NewGuid():N}");

    public void PostConfigure(string? name, KeyManagementOptions options)
    {
        if (options.XmlRepository is null or FileSystemXmlRepository)
            options.XmlRepository = new FileSystemXmlRepository(new DirectoryInfo(Folder), NullLoggerFactory.Instance);
    }

    public void Delete()
    {
        if (Directory.Exists(Folder))
            Directory.Delete(Folder, recursive: true);
    }
}

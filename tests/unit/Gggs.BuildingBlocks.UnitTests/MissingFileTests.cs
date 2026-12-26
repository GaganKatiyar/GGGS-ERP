using Gggs.BuildingBlocks.Domain.Exceptions;
using Gggs.BuildingBlocks.Files;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shouldly;

namespace Gggs.BuildingBlocks.UnitTests;

public sealed class MissingFileTests
{
    [Fact]
    public async Task AFileThatIsNoLongerThere_IsNotFound_NotAServerError()
    {
        var storage = new FileSystemFileStorage(
            Options.Create(new FileSystemStorageOptions { RootPath = Path.Combine(Path.GetTempPath(), $"peopleos-missing-{Guid.NewGuid():N}") }),
            NullLogger<FileSystemFileStorage>.Instance);

        await Should.ThrowAsync<NotFoundException>(() => storage.OpenReadAsync("banners/gone.png", TestContext.Current.CancellationToken));
    }
}

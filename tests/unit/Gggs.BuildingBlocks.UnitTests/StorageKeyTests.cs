using Gggs.BuildingBlocks.Files;
using Shouldly;

namespace Gggs.BuildingBlocks.UnitTests;

/// <summary>
/// Storage keys are the one place where a caller-supplied string becomes a path. Everything that
/// could turn that into a file outside the installation's storage root - traversal, an absolute
/// path, a drive letter - is rejected here, so neither adapter has to get it right twice.
/// </summary>
public sealed class StorageKeyTests
{
    [Theory]
    [InlineData("../../etc/passwd")]
    [InlineData("employee/../../salary.pdf")]
    [InlineData("C:/Windows/System32/config/sam")]
    [InlineData("employee//doc.pdf")]
    [InlineData("employee/doc.pdf:alternate")]
    [InlineData("employee/\u0000doc.pdf")]
    [InlineData("employee/<script>.pdf")]
    public void Sanitize_RejectsUnsafeKeys(string candidate)
    {
        Should.Throw<ArgumentException>(() => StorageKey.Sanitize(candidate));
    }

    [Fact]
    public void Sanitize_NormalizesBackslashesAndTrimsSeparators()
    {
        StorageKey.Sanitize(@"\employee\abc\doc.pdf\").ShouldBe("employee/abc/doc.pdf");
    }

    [Fact]
    public void Sanitize_KeepsAnOrdinaryKeyAsItIs()
    {
        StorageKey.Sanitize("employee/abc/doc/v1/passport.pdf").ShouldBe("employee/abc/doc/v1/passport.pdf");
    }
}

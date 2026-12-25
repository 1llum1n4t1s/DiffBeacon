using DiffBeacon.Core;
using DiffBeacon.Tests.Shared;

namespace DiffBeacon.Core.Tests;

public sealed class PathInputTests : IDisposable
{
    private const string Space = "\u3000";
    private readonly TemporaryDirectory directory = new();

    public void Dispose() => directory.Dispose();

    [Fact]
    public void KeepsTheSpacedNameWhenBothExist()
    {
        var plain = directory.Combine("out");
        Directory.CreateDirectory(plain);
        Directory.CreateDirectory(plain + Space);

        Assert.Equal(plain + Space, PathInput.Trim(plain + Space));
    }

    [Fact]
    public void KeepsTheSpacedNameWhenOnlyItExists()
    {
        var spaced = directory.Combine("out") + Space;
        File.WriteAllText(spaced, "");

        Assert.Equal(spaced, PathInput.Trim(spaced));
    }

    [Fact]
    public void TrimsWhenNeitherExists()
    {
        var plain = directory.Combine("out");

        Assert.Equal(plain, PathInput.Trim(plain + Space));
    }
}

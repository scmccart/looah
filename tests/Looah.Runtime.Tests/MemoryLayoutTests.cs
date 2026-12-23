namespace Looah.Runtime.Tests;

public class MemoryLayoutTests
{
    // An exact match: too small a size lets scripts pass the limit, too large a one refuses them early.
    [Fact]
    public void What_is_charged_is_what_dotnet_allocates() =>
        Assert.All(MemoryLayout.Check(), size => Assert.True(size.Charged == size.Allocated, $"{size.Name}: charged {size.Charged}, allocated {size.Allocated}"));
}

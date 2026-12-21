using Xunit;

namespace EmailService.Tests;

public class AlertEmailDeduplicatorTests
{
    [Fact]
    public void ShouldSuppress_DuplicateAlertWithinTwoMinutes()
    {
        var cache = new AlertEmailDeduplicator();
        var firstAttempt = DateTimeOffset.UtcNow;

        Assert.False(cache.ShouldSuppress("application\nexception", firstAttempt));
        Assert.True(cache.ShouldSuppress("application\nexception", firstAttempt.AddMinutes(1)));
        Assert.False(cache.ShouldSuppress("application\nexception", firstAttempt.AddMinutes(2)));
    }

    [Fact]
    public void Remove_AllowsFailedAlertToBeRetried()
    {
        var cache = new AlertEmailDeduplicator();
        var now = DateTimeOffset.UtcNow;

        Assert.False(cache.ShouldSuppress("application\nexception", now));
        cache.Remove("application\nexception");

        Assert.False(cache.ShouldSuppress("application\nexception", now.AddSeconds(1)));
    }
}

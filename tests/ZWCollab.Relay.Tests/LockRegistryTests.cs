using Xunit;

public class LockRegistryTests
{
    [Fact]
    public void Acquire_GrantsFirstCaller_AndDeniesSecond()
    {
        using var reg = new LockRegistry(ttlSeconds: 30, sweepMs: 60000);
        Assert.True(reg.TryAcquire("doc", "1A3", "PC-A", "tokA", out _));
        Assert.False(reg.TryAcquire("doc", "1A3", "PC-B", "tokB", out _));
        Assert.True(reg.IsLockedByOther("doc", "1A3", "tokB"));
    }

    [Fact]
    public void SameToken_CanReacquire()
    {
        using var reg = new LockRegistry(ttlSeconds: 30, sweepMs: 60000);
        Assert.True(reg.TryAcquire("doc", "1A3", "PC-A", "tokA", out _));
        Assert.True(reg.TryAcquire("doc", "1A3", "PC-A", "tokA", out _));
    }

    [Fact]
    public void Renew_WithWrongToken_Fails()
    {
        using var reg = new LockRegistry(ttlSeconds: 30, sweepMs: 60000);
        Assert.True(reg.TryAcquire("doc", "1A3", "PC-A", "tokA", out _));
        Assert.False(reg.Renew("doc", "1A3", "tokB"));
    }

    [Fact]
    public void ExpiredLock_CanBeTakenOver()
    {
        using var reg = new LockRegistry(ttlSeconds: 1, sweepMs: 60000);
        Assert.True(reg.TryAcquire("doc", "1A3", "PC-A", "tokA", out _));
        Thread.Sleep(1100);
        Assert.True(reg.TryAcquire("doc", "1A3", "PC-B", "tokB", out _));
    }

    [Fact]
    public void Janitor_ExpiresStaleLock_AndFiresEvent()
    {
        using var reg = new LockRegistry(ttlSeconds: 1, sweepMs: 200);
        LockLease? expired = null;
        reg.LockExpired += l => expired = l;
        Assert.True(reg.TryAcquire("doc", "1A3", "PC-A", "tokA", out _));
        Thread.Sleep(1500);
        Assert.NotNull(expired);
        Assert.Equal("1A3", expired!.Handle);
    }

    [Fact]
    public void Release_RemovesLock_AndFiresEvent()
    {
        using var reg = new LockRegistry(ttlSeconds: 30, sweepMs: 60000);
        LockLease? released = null;
        reg.LockReleased += l => released = l;
        Assert.True(reg.TryAcquire("doc", "1A3", "PC-A", "tokA", out _));
        reg.Release("doc", "1A3", "tokA");
        Assert.NotNull(released);
        Assert.False(reg.IsLockedByOther("doc", "1A3", "tokB"));
    }

    [Fact]
    public void DifferentHandles_AreIndependent()
    {
        using var reg = new LockRegistry(ttlSeconds: 30, sweepMs: 60000);
        Assert.True(reg.TryAcquire("doc", "1A3", "PC-A", "tokA", out _));
        Assert.True(reg.TryAcquire("doc", "2B4", "PC-B", "tokB", out _));
    }
}

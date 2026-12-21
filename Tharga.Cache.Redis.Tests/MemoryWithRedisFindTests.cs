using AwesomeAssertions;
using Moq;
using Tharga.Cache.Core;
using Tharga.Cache.Persist;
using Xunit;

namespace Tharga.Cache.Redis.Tests;

public class MemoryWithRedisFindTests
{
#pragma warning disable CS0618 // MemoryWithRedis is obsolete but still shipped, so its behaviour is still tested.
    [Fact]
    public async Task FindAsync_returns_what_Redis_finds()
    {
        //Arrange
        var key = new Key("String.k1", new Dictionary<string, string> { { "A", "a1" } });
        var item = new CacheItem<string> { KeyParts = key.KeyParts, CreateTime = DateTime.UtcNow, Data = "a" };
        var redis = new Mock<IRedis>();
        redis.Setup(x => x.FindAsync<string>(It.IsAny<Key>())).Returns(new[] { (key, item) }.ToAsyncEnumerable());
        var sut = new MemoryWithRedis(Mock.Of<IMemory>(), redis.Object, Mock.Of<IManagedCacheMonitor>());

        //Act
        var found = new List<(Key Key, CacheItem<string> CacheItem)>();
        await foreach (var result in sut.FindAsync<string>(KeyBuilder.Set("A", "a1")))
        {
            found.Add(result);
        }

        //Assert
        found.Should().ContainSingle();
        found[0].Key.Value.Should().Be("String.k1");
        found[0].CacheItem.Data.Should().Be("a");
    }
#pragma warning restore CS0618
}

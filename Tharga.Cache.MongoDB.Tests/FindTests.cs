using AwesomeAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MongoDB.Driver;
using Moq;
using Tharga.Cache.Core;
using Tharga.Cache.Persist;
using Tharga.MongoDB;
using Xunit;
using Sut = Tharga.Cache.MongoDB.MongoDB;

namespace Tharga.Cache.MongoDB.Tests;

public class FindTests
{
    private const string PartName = "Tenant";
    private const string PartValue = "42";

    private readonly Mock<ICacheRepositoryCollection> _collection = new();
    private readonly Sut _sut;

    public FindTests()
    {
        var collectionProvider = new Mock<ICollectionProvider>();
        collectionProvider
            .Setup(x => x.GetCollection<ICacheRepositoryCollection, CacheEntity, string>(It.IsAny<DatabaseContext>()))
            .Returns(_collection.Object);

        _sut = new Sut(collectionProvider.Object, Mock.Of<IManagedCacheMonitor>(), Options.Create(new MongoDBCacheOptions()), Mock.Of<ILogger<Sut>>());
    }

    [Fact]
    public async Task SetAsync_StoresTheKeyParts()
    {
        CacheEntity stored = null;
        _collection
            .Setup(x => x.AddOrReplaceAsync(It.IsAny<CacheEntity>(), It.IsAny<IClientSessionHandle>(), It.IsAny<CancellationToken>()))
            .Callback<CacheEntity, IClientSessionHandle, CancellationToken>((e, _, _) => stored = e)
            .ReturnsAsync((EntityChangeResult<CacheEntity>)null);

        await _sut.SetAsync("String.k1", Item("a", (PartName, PartValue)), false);

        stored.KeyParts.Should().BeEquivalentTo(new Dictionary<string, string> { { PartName, PartValue } });
    }

    [Fact]
    public async Task FindAsync_ReturnsTheStoredKeyWithItsKeyParts()
    {
        Return(Entity<string>("String.k1", "a", (PartName, PartValue)));

        var found = await Find<string>(KeyBuilder.Set(PartName, PartValue));

        found.Should().ContainSingle();
        found[0].Key.Value.Should().Be("String.k1");
        found[0].Key.KeyParts.Should().BeEquivalentTo(new Dictionary<string, string> { { PartName, PartValue } });
        found[0].CacheItem.Data.Should().Be("a");
    }

    [Fact]
    public async Task FindAsync_WithoutKeyParts_ReturnsAnEntryStoredWithoutThem()
    {
        Return(Entity<string>("String.k1", "a"));

        var found = await Find<string>(null);

        found.Should().ContainSingle();
        found[0].Key.KeyParts.Should().BeEmpty();
    }

    [Fact]
    public async Task DropAsync_ByKeyParts_DropsEveryEntryFindReturns()
    {
        Return(Entity<string>("String.k1", "a", (PartName, PartValue)), Entity<string>("String.k2", "b", (PartName, PartValue)));
        var deleted = new List<string>();
        _collection
            .Setup(x => x.DeleteOneAsync(It.IsAny<FilterDefinition<CacheEntity>>(), It.IsAny<OneOption<CacheEntity>>(), It.IsAny<IClientSessionHandle>(), It.IsAny<CancellationToken>()))
            .Callback<FilterDefinition<CacheEntity>, OneOption<CacheEntity>, IClientSessionHandle, CancellationToken>((f, _, _, _) => deleted.Add(FindFilterServerTests.RenderedId(f)))
            .ReturnsAsync(Entity<string>("dropped", "x"));

        var dropped = await BuildCache().DropAsync<string>(KeyBuilder.Set(PartName, PartValue));

        dropped.Should().Be(2);
        deleted.Should().BeEquivalentTo("String.k1", "String.k2");
    }

    private ICache BuildCache()
    {
        var options = new CacheOptions();
        options.RegisterType<string, IMongoDB>();
        var persistLoader = new Mock<IPersistLoader>();
        persistLoader.Setup(x => x.GetPersist(It.IsAny<Type>())).Returns(_sut);
        var cacheMonitor = new CacheMonitor(persistLoader.Object, options);
        var fetchQueue = new FetchQueue(cacheMonitor, options, null);
        return new TimeToLiveCache(cacheMonitor, persistLoader.Object, fetchQueue, options, null);
    }

    private void Return(params CacheEntity[] entities)
    {
        _collection
            .Setup(x => x.GetAsync(It.IsAny<FilterDefinition<CacheEntity>>(), It.IsAny<Options<CacheEntity>>(), It.IsAny<CancellationToken>()))
            .Returns(entities.ToAsyncEnumerable());
    }

    private async Task<List<(Key Key, CacheItem<T> CacheItem)>> Find<T>(Key key)
    {
        var result = new List<(Key, CacheItem<T>)>();
        await foreach (var item in _sut.FindAsync<T>(key))
        {
            result.Add(item);
        }

        return result;
    }

    internal static CacheEntity Entity<T>(string id, string data, params (string Name, string Value)[] parts)
    {
        return new CacheEntity
        {
            Id = id,
            Type = typeof(T).AssemblyQualifiedName,
            Data = System.Text.Json.JsonSerializer.Serialize(data),
            CreateTime = DateTime.UtcNow,
            StaleWhileRevalidate = false,
            KeyParts = parts.Length == 0 ? null : parts.ToDictionary(x => x.Name, x => x.Value)
        };
    }

    private static CacheItem<T> Item<T>(T data, params (string Name, string Value)[] parts)
    {
        return new CacheItem<T>
        {
            KeyParts = parts.ToDictionary(x => x.Name, x => x.Value),
            CreateTime = DateTime.UtcNow,
            Data = data
        };
    }
}

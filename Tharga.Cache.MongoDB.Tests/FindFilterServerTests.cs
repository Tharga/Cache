using AwesomeAssertions;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;
using Xunit;
using Sut = Tharga.Cache.MongoDB.MongoDB;

namespace Tharga.Cache.MongoDB.Tests;

/// <summary>
/// Runs the filter that FindAsync sends against a MongoDB server on localhost, so the stored shape of the key parts and
/// the query over them are checked together. Skipped when no server answers.
/// </summary>
[Trait("Category", "Integration")]
public sealed class FindFilterServerTests : IAsyncLifetime
{
    private const string ServerUrl = "mongodb://localhost:27017/?serverSelectionTimeoutMS=2000";
    private const string CollectionName = "_cache";

    private readonly string _databaseName = $"Tharga_Cache_FindFilterTests_{Guid.NewGuid():N}";
    private MongoClient _client;
    private IMongoCollection<CacheEntity> _collection;
    private bool _available;

    public async ValueTask InitializeAsync()
    {
        _client = new MongoClient(ServerUrl);
        try
        {
            await _client.GetDatabase("admin").RunCommandAsync<BsonDocument>(new BsonDocument("ping", 1));
            _available = true;
        }
        catch (TimeoutException)
        {
            return;
        }

        _collection = _client.GetDatabase(_databaseName).GetCollection<CacheEntity>(CollectionName);
        await _collection.InsertManyAsync(
        [
            FindTests.Entity<string>("String.k1", "a", ("A", "a1"), ("B", "b1")),
            FindTests.Entity<string>("String.k2", "b", ("A", "a1"), ("B", "b2")),
            FindTests.Entity<string>("String.k3", "c", ("A", "a2")),
            FindTests.Entity<string>("String.k4", "d"),
            FindTests.Entity<int>("Int32.k5", "1", ("A", "a1")),
            FindTests.Entity<System.Text.StringBuilder>("StringBuilder.k6", "e", ("A", "a1"))
        ]);
    }

    public async ValueTask DisposeAsync()
    {
        if (_available) await _client.DropDatabaseAsync(_databaseName);
        _client?.Dispose();
    }

    [Fact]
    public async Task OneKeyPart_MatchesEveryEntryOfTheTypeThatHasIt()
    {
        var ids = await FindIds<string>(KeyBuilder.Set("A", "a1"));

        ids.Should().BeEquivalentTo("String.k1", "String.k2");
    }

    [Fact]
    public async Task TwoKeyParts_MatchOnlyEntriesThatHaveBoth()
    {
        var ids = await FindIds<string>(KeyBuilder.Set("A", "a1").Set("B", "b2"));

        ids.Should().BeEquivalentTo("String.k2");
    }

    [Fact]
    public async Task NoKeyParts_MatchEveryEntryOfTheType()
    {
        var ids = await FindIds<string>(KeyBuilder.Empty);

        ids.Should().BeEquivalentTo("String.k1", "String.k2", "String.k3", "String.k4");
    }

    [Fact]
    public async Task NoKey_MatchesEveryEntryOfTheType()
    {
        var ids = await FindIds<int>(null);

        ids.Should().BeEquivalentTo("Int32.k5");
    }

    private async Task<List<string>> FindIds<T>(Key key)
    {
        if (!_available) Assert.Skip($"No MongoDB server answered at {ServerUrl}.");

        var found = await _collection.Find(Sut.FindFilter<T>(key)).ToListAsync(TestContext.Current.CancellationToken);
        return found.Select(x => x.Id).ToList();
    }

    internal static string RenderedId(FilterDefinition<CacheEntity> filter)
    {
        var rendered = filter.Render(new RenderArgs<CacheEntity>(BsonSerializer.SerializerRegistry.GetSerializer<CacheEntity>(), BsonSerializer.SerializerRegistry));
        return rendered["_id"].AsString;
    }
}

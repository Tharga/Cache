using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using MongoDB.Bson;
using MongoDB.Driver;
using Tharga.Cache.Core;
using Tharga.MongoDB;

namespace Tharga.Cache.MongoDB;

internal class MongoDB : IMongoDB
{
    private const string KeyPartName = "k";
    private const string KeyPartValue = "v";

    private readonly ILogger<MongoDB> _logger;
    private readonly ICollectionProvider _collectionProvider;
    private readonly MongoDBCacheOptions _options;

    public MongoDB(ICollectionProvider collectionProvider, IManagedCacheMonitor cacheMonitor, IOptions<MongoDBCacheOptions> options, ILogger<MongoDB> logger)
    {
        _collectionProvider = collectionProvider;
        _logger = logger;
        _options = options.Value;
    }

    public async Task<CacheItem<T>> GetAsync<T>(Key key)
    {
        var collection = GetCollection();

        var item = await collection.GetOneAsync(key.Value);
        if (item != null)
        {
            if (!item.StaleWhileRevalidate && item.FreshSpan.HasValue && item.FreshSpan.Value != TimeSpan.MaxValue && item.CreateTime.Add(item.FreshSpan.Value) < DateTime.UtcNow)
            {
                await collection.DeleteOneAsync(ById(item.Id));
                return null;
            }

            return ToCacheItem<T>(item, key.KeyParts);
        }

        return null;
    }

    public async IAsyncEnumerable<(Key Key, CacheItem<T> CacheItem)> FindAsync<T>(Key key)
    {
        var collection = GetCollection();
        await foreach (var item in collection.GetAsync(FindFilter<T>(key)))
        {
            var keyParts = item.KeyParts ?? [];
            yield return (new Key(item.Id, keyParts), ToCacheItem<T>(item, keyParts));
        }
    }

    /// <summary>
    /// Every entry of <typeparamref name="T"/> that carries all of the key's parts. The id prefix is the type name that
    /// every cache key starts with, and the stored type is matched by full name, whatever assembly version wrote it.
    /// </summary>
    internal static FilterDefinition<CacheEntity> FindFilter<T>(Key key)
    {
        var builder = Builders<CacheEntity>.Filter;
        var typeName = builder.Regex(x => x.Id, new BsonRegularExpression($"^{Regex.Escape(typeof(T).Name)}\\."));
        var storedType = builder.Regex(x => x.Type, new BsonRegularExpression($"^{Regex.Escape(typeof(T).FullName ?? typeof(T).Name)},"));
        var keyParts = (key?.KeyParts ?? []).Select(x => builder.ElemMatch<KeyValuePair<string, string>>(nameof(CacheEntity.KeyParts), new BsonDocument { { KeyPartName, x.Key }, { KeyPartValue, x.Value } }));
        return builder.And(new[] { typeName, storedType }.Concat(keyParts));
    }

    private static CacheItem<T> ToCacheItem<T>(CacheEntity item, Dictionary<string, string> keyParts)
    {
        return new CacheItem<T>
        {
            KeyParts = keyParts,
            CreateTime = item.CreateTime,
            Data = JsonSerializer.Deserialize<T>(item.Data),
            FreshSpan = item.FreshSpan,
            UpdateTime = item.UpdateTime,
            LoadDuration = item.LoadDuration,
        };
    }

    public async Task SetAsync<T>(Key key, CacheItem<T> cacheItem, bool staleWhileRevalidate)
    {
        var item = JsonSerializer.Serialize(cacheItem);
        if (Debugger.IsAttached)
        {
            var convertedBack = JsonSerializer.Deserialize<CacheItem<T>>(item);
            var itemAgain = JsonSerializer.Serialize(convertedBack);
            if (itemAgain != item) throw new InvalidOperationException("Failed to serialize/deserialize back to same result.");
        }

        var entity = new CacheEntity
        {
            Id = key,
            Type = typeof(T).AssemblyQualifiedName,
            Data = JsonSerializer.Serialize(cacheItem.Data),
            CreateTime = cacheItem.CreateTime,
            FreshSpan = cacheItem.FreshSpan,
            UpdateTime = cacheItem.UpdateTime,
            StaleWhileRevalidate = staleWhileRevalidate,
            LoadDuration = cacheItem.LoadDuration,
            KeyParts = cacheItem.KeyParts is { Count: > 0 } ? cacheItem.KeyParts : null
        };

        var collection = GetCollection();
        await collection.AddOrReplaceAsync(entity);
    }

    public Task<bool> BuyMoreTime<T>(Key key)
    {
        return SetUpdateTime(key, DateTime.UtcNow);
    }

    public Task<bool> Invalidate<T>(Key key)
    {
        return SetUpdateTime(key, DateTime.MinValue);
    }

    public async Task<bool> DropAsync<T>(Key key)
    {
        var collection = GetCollection();
        var item = await collection.DeleteOneAsync(ById(key.Value));
        return item != null;
    }

    /// <summary>
    /// The id of a cache entity as an explicit filter.
    /// </summary>
    /// <remarks>
    /// There is no DeleteOneAsync(TKey) overload, so a bare string is picked up by
    /// DeleteOneAsync(FilterDefinition&lt;CacheEntity&gt;) through the driver's implicit
    /// string -&gt; JsonFilterDefinition conversion. That compiles, and then Mongo parses the
    /// cache key as a JSON filter document: "JSON reader was expecting a value but found 'MyType'".
    /// Building the filter here means the key can only ever be read as an id.
    /// </remarks>
    private static FilterDefinition<CacheEntity> ById(string id)
    {
        return new FilterDefinitionBuilder<CacheEntity>().Eq(x => x.Id, id);
    }

    private async Task<bool> SetUpdateTime(Key key, DateTime updateTime)
    {
        var collection = GetCollection();
        var update = new UpdateDefinitionBuilder<CacheEntity>().Set(x => x.UpdateTime, updateTime);
        var result = await collection.UpdateOneAsync(ById(key.Value), update, OneOption<CacheEntity>.SingleOrDefault);
        return result.Before != null;
    }

    public async Task<(bool Success, string Message)> CanConnectAsync()
    {
        try
        {
            var collection = GetCollection();
            var cnt = await collection.CountAsync(x => true);
            return (true, $"There {(cnt == 1 ? "is" : "are")} {cnt} record{(cnt == 1 ? "" : "s")} cached.");
        }
        catch (Exception e)
        {
            _logger?.LogError(e, e.Message);
            return (false, e.Message);
        }
    }

    private ICacheRepositoryCollection GetCollection()
    {
        var databaseContext = new DatabaseContext
        {
            CollectionName = _options.CollectionName,
            ConfigurationName = _options.ConfigurationName
        };
        var collection = _collectionProvider.GetCollection<ICacheRepositoryCollection, CacheEntity, string>(databaseContext);
        return collection;
    }

    public void Dispose()
    {
    }

    public ValueTask DisposeAsync()
    {
        return ValueTask.CompletedTask;
    }
}


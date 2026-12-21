using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Bson.Serialization.Options;
using Tharga.MongoDB;

namespace Tharga.Cache.MongoDB;

public record CacheEntity : EntityBase<string>
{
    public required string Type { get; init; }
    public required string Data { get; init; }
    public required DateTime CreateTime { get; init; }

    [BsonIgnoreIfDefault]
    public DateTime? UpdateTime { get; init; }

    [BsonIgnoreIfDefault]
    public TimeSpan? FreshSpan { get; init; }

    [BsonIgnoreIfDefault]
    public required bool StaleWhileRevalidate { get; init; }

    [BsonIgnoreIfDefault]
    public TimeSpan? LoadDuration { get; init; }

    /// <summary>
    /// The key parts the entry was cached with, so it can be found and dropped by them. Null for an entry cached without
    /// key parts, or before 1.3.
    /// </summary>
    [BsonIgnoreIfNull]
    [BsonDictionaryOptions(DictionaryRepresentation.ArrayOfDocuments)]
    public Dictionary<string, string> KeyParts { get; init; }
}
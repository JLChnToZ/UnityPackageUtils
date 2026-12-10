using System;
using System.Collections.Generic;
using System.IO;

namespace JLChnToZ.UnityPackageUtil {
    sealed class MergeAsset {
        public MergeAsset(Guid guid, string path, string assetPath, string metaPath) {
            this.guid = guid;
            this.path = path;
            this.assetPath = assetPath;
            this.metaPath = metaPath;
        }

        public Guid guid { get; }
        public string path { get; }
        public string assetPath { get; }
        public string metaPath { get; }
    }

    sealed class MergeInventory {
        readonly Dictionary<Guid, MergeAsset> byGuid = new();
        readonly Dictionary<string, Guid> byPath = new(StringComparer.OrdinalIgnoreCase);

        public void Add(MergeAsset asset) {
            if (byGuid.ContainsKey(asset.guid))
                throw new InvalidDataException($"Duplicate GUID in inventory: {asset.guid:N} ({asset.path})");
            if (byPath.TryGetValue(asset.path, out var existingGuid))
                throw new InvalidDataException($"Duplicate path in inventory: {asset.path} ({existingGuid:N}, {asset.guid:N})");
            byGuid.Add(asset.guid, asset);
            byPath.Add(asset.path, asset.guid);
        }

        public bool TryGet(Guid guid, out MergeAsset? asset) => byGuid.TryGetValue(guid, out asset);
        public bool TryGetPath(string path, out Guid guid) => byPath.TryGetValue(path, out guid);
        public IEnumerable<Guid> Guids => byGuid.Keys;
        public int Count => byGuid.Count;
    }
}

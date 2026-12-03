### 2026-12-03 — KAR-523: no more "DISCARDING the 70 stored document(s)" at startup

- **Symptom** (owner's startup log): `[Database] Unable to read collection
  engine.world.ClusterDesc - DISCARDING the 70 stored document(s) ... RelaxedStreetHeight does
  not have a default constructor`, on every start.
- **Cause, known since WP-B6** (`ClusterCacheVersionTests`, `DBStorageCollectionTests`):
  `GenerateClustersOperator` stored the cluster list in the world cache and tried to read it
  back. `ClusterDesc` carries its street height source, which LiteDB cannot rebuild, so the read
  never worked: every start threw the 70 documents away and generated the list anyway. Since
  KAR-510 that is logged as an Error — which is what the owner saw.
- **Fix:** the list is no longer stored or read; it is generated on every start, which is what
  has always happened. Not a `[BsonIgnore]`: that would wake a load path that has never run,
  hand back ClusterDescs with only their public fields, and keep serving stale cities after any
  change to their generation — all to save generating 70 descriptions, a pure function of the
  seed. Old cache files keep their unread documents until the next `ClusterStorage.DbVersion`
  bump deletes the file.
- **Test:** `ClusterCacheVersionTests.TheGameNeitherStoresNorReadsTheClusterList` (fails on the
  old operator). xUnit outside `engine.streets` 1411; TALE 133/133.

# Changelog

## Versioning

The package version is `<RocksDbVersion>.<Revision>`, so `11.8.1.1` wraps RocksDb 11.8.1.

Breaking changes land only when `RocksDbVersion` changes. A revision bump alone, `11.8.1.1` to `11.8.1.2`, never breaks source or binary compatibility. A RocksDb version bump already means a different native library and a required re-test, which is the point at which API cleanup costs least.

## Unreleased

### Added

- **`WriteBatch.FromData`**, which rebuilds a batch from the bytes
  `GetData` returns, so a batch can cross a process boundary. It refuses data
  shorter than RocksDb's 12-byte batch header, which RocksDb itself would read
  past.
- **A replication guide**, `docs/articles/replication.md`, and
  **`Samples/ReplicationSample`**: a primary and a replica kept in step by
  replaying the write-ahead log, using the replica's own sequence number as
  its position, with a planned switchover.

### Fixed

- **The documentation of `RocksDb.GetUpdatesSince` and `WalIterator`** said
  that asking for a sequence number older than the retained log fails. It
  does not reliably fail: the iterator can start at a later batch instead,
  so each batch's sequence number has to be checked. The exception it does
  throw is for a sequence number not yet written.

## 11.14.0.1

Upgrades the native library from RocksDb 11.13.2 to 11.14.0, which added 21 exported C functions and removed none, taking the bindings from 1,770 to 1,791. No export changed signature. Two tickers were added at the end of `Ticker`, `RemoteCompactInputBlobFileCount` and `RemoteCompactBlobResultDeclinedCount`, so no existing value moved. Of the hand-mirrored enums, only `Env::Priority` changed upstream, gaining `READ`, and the wrapper does not mirror it.

### Breaking changes

None.

### Deprecated

- **`BlockBasedTableOptions.UseUdiAsPrimaryIndex` and `FailIfNoUdiOnOpen`**
  are `[Obsolete]`, following RocksDb 11.14, which deprecated both in favour of
  `index_mode`. They still work; set `IndexMode` to
  `BlockBasedTableIndexMode.CustomDefault` or `StandardRequired` instead. Once
  `IndexMode` has been set, RocksDb ignores them whichever order they are set
  in. They will be removed when RocksDb removes their C API.

### Changed

- **`RocksDb.Net.Runtimes` dependency** is `[11.14.0.1, 11.14.1)`.
- **`TransactionDb.MultiGet` within one column family uses RocksDb 11.14's
  batched read**, `rocksdb_transactiondb_batched_multi_get_cf`, as
  `RocksDb.MultiGet` already did. It sorts the keys and reads blocks in
  batches, and copies each value once, straight from the block cache or
  memtable, where `rocksdb_transactiondb_multi_get` built a `std::string` and a
  `malloc` buffer per value first. Results are the same. The cross-family
  overload is unchanged.
- **Ingested and imported files keep their recorded creation time** (RocksDb
  11.14). They used to be aged from the moment they were added; old data can
  now be due for periodic compaction, or with FIFO compaction for TTL deletion,
  as soon as it lands. `RejectTooOldFile` below refuses such files instead.
- **Asynchronous reads are charged to the rate limiter** (RocksDb 11.14).
  With `ReadOptions.AsyncIo`, `MultiGet` and iterator prefetching now count
  against `DbOptions.RateLimiter` at `ReadOptions.RateLimiterPriority`, as
  synchronous reads already did.

### Added

- **`TransactionDb.MultiGetPinned`**, the batched copy-free read outside a
  transaction, the counterpart of `RocksDb.MultiGetPinned`.
- **`BlockBasedTableOptions.IndexMode`** and the
  **`BlockBasedTableIndexMode`** enum (experimental in RocksDb): which indexes
  an SST is built with when a user-defined index factory is configured, and
  which one reads use by default.
- **`ReadOptions.ReadIndex`** and the **`ReadIndex`** enum (experimental in
  RocksDb): the per-read override of that choice.
  `SetTableIndexFactoryFromString` sets it to `PreferCustom` and
  `ClearTableIndexFactory` back to `Default`, as RocksDb does.
- **`TableProperties.StandardIndexIsStub`**, true for a file written under
  `BlockBasedTableIndexMode.CustomOnly`.
- **`IngestExternalFileOptions.RejectTooOldFile`** and
  **`ImportColumnFamilyOptions.RejectTooOldFile`**, which fail the operation
  rather than add a file already older than `PeriodicCompactionSeconds`, or
  for FIFO compaction `Ttl`, allows.
- **`CompactRangeOptions.SkipMissingBlobFiles`**, an offline repair that
  discards values referencing blob files missing from the database's metadata.

### Not wrapped

The rest of the new C API is reachable from `NativeMethods` only: the
separate remote-compaction pool option and its job-info flags (this library
does not expose remote compaction), and the trace option
`include_read_write_options` (it does not expose tracing). RocksDb 11.14's
`mutex_hold_log_threshold_us` has no C setter but can be set through
`RocksDb.SetDbOptions`. Split and merge, live tuning,
`CompactionFilter::GetMergeOrder` and the new SST provenance metadata have no
C API yet.

## 11.13.2.1

Upgrades the native library from RocksDb 11.12.0 to 11.13.2, which added two exported C functions and removed none, taking the bindings from 1,768 to 1,770. No export changed signature, no ticker or histogram was added or retired, and none of the hand-mirrored enums changed upstream.

### Breaking changes

None.

### Changed

- **`RocksDb.Net.Runtimes` dependency** is `[11.13.2.1, 11.13.3)`.
- **Retryable background errors with auto-resume disabled.** With
  `MaxBgErrorResumeCount` at 0 or below, RocksDb 11.13 stops writes on any
  retryable background IO error, including one during compaction that it would
  previously have retried by rescheduling the compaction. The C API has no
  `Resume`, so through this library writes stay stopped until the database is
  reopened.

### Added

- **`DbOptions.TrackOptionsFileNumberInManifest`** (experimental in RocksDb),
  which commits each OPTIONS file through a MANIFEST record so that an OPTIONS
  file written but never committed is not taken as current. Any version you
  might roll back to must be RocksDb 11.13 or later before it is enabled, as
  older versions cannot parse the OPTIONS files it writes.

## 11.12.0.1

Upgrades the native library from RocksDb 11.8.1 to 11.12.0, which added 26 exported C functions and removed three, taking the bindings from 1,745 to 1,768. RocksDb tagged this release `v11.12`; the package keeps the three-part `11.12.0`, as `RocksDb.Net.Runtimes` does.

### Breaking changes

Only members that existed in 11.8.1.3 are listed.

| Change | Migration |
| -------- | ----------- |
| Removed `IngestExternalFileOptions.WriteGlobalSeqno` | RocksDb 11.12 removed the option and its C API. The global sequence number is always kept in the MANIFEST now, and the file is never rewritten. Delete the line |
| Removed `TableProperties.ExternalSstFileGlobalSeqnoOffset` | RocksDb 11.12 removed the property along with `WriteGlobalSeqno`, which was the only thing that wrote at that offset |
| `TableProperties.CreationTime` is an obsolete alias of the new `OldestAncestorTime`, without an `init` accessor | RocksDb renamed it because it holds the oldest time among a file's ancestors, not the file's own creation time, which is `FileCreationTime`. Reading `CreationTime` still works with a warning; an object initializer that set it must set `OldestAncestorTime`. `TablePropertiesView.CreationTime` is an obsolete alias too |

### Changed

- **The package ships `net8.0` and `net10.0` assemblies, no longer
  `net9.0`.** The library has no framework-specific code, so the three were
  the same source compiled three times. A .NET 9 application now resolves the
  `net8.0` assembly, with no change in behaviour and nothing to do; .NET 9
  reaches end of support on November 10, 2026. Removing a framework is only
  allowed on a RocksDb version bump, which is why it happens here.
- **`MultiGet` within one column family makes one native allocation per
  batch instead of one per value.** It uses RocksDb 11.9's
  `rocksdb_batched_multi_get_pinned_cf`, which keeps the batch's pinned values
  and errors in a single object, where the previous call allocated and then
  destroyed a `rocksdb_pinnableslice_t` for each value found. Results, order
  and errors are unchanged. `MultiGetPinned`, which hands out a disposable
  slice per key, and `MultiGet` across column families use the calls they did.
- **`MultiGet` with `ReadTier.BlockCache` no longer reads from disk.** This
  is RocksDb 11.12's fix: a key whose data block is not cached now fails with
  `Incomplete`, as `Get` already did, instead of silently doing the I/O the
  tier was meant to rule out. Code that relied on the old behaviour to fetch
  uncached keys will now see an exception for them.
- **`EventListener.Subscribed` documentation corrected.** It said a listener
  overriding no events allocates half what one overriding five does. That was
  true of the reflection check it replaced in 11.8.1.2; since then, a listener
  that overrides nothing still receives every event and builds its info
  object. Override `Subscribed` to narrow it, which the benchmarks now measure:
  subscribed to nothing, a listener allocates what no listener does.
- **`RocksDb.Net.Runtimes` dependency** is `[11.12.0.1, 11.12.1)`. The floor
  was revision 2 for 11.8.1 because revision 1 lacked the third-party licence
  notices; the first 11.12.0 revision already carries them.
- **The generator finds a two-part upstream tag.** It fetched `v11.12.0`,
  which does not exist; for a `.0` patch it now falls back to `v11.12`, and
  the generated files record the tag actually read.

### Added

- **`IoActivity.LazyResolve`**, the activity RocksDb 11.12 reports while
  resolving lazily read wide columns.
- **Four new tickers**, `Ticker.BlobDbLazyReadCount`, `BlobDbLazyReadBytes`,
  `BlobDbLazyPartialReadCount` and `BlobDbLazyPartialBytesSaved`, appended
  after the existing ones, so no existing value moves.
- **`TableProperties.OldestAncestorTime`** and
  **`TablePropertiesView.OldestAncestorTime`**, the new name for
  `CreationTime` (see above).
- **`WriteBufferManager.FlushPolicy`** and the `WriteBufferFlushPolicy` enum,
  with `Create` overloads that take one. When the budget is exceeded, a
  manager can now flush the largest memtable instead of the oldest, or, with
  `LargestAcrossDbs`, whichever database sharing it would free the most
  memory. An undefined value throws, where RocksDb would silently ignore it.
- **`BlockBasedTableOptions.OptimizeKeyCommonPrefix`**, which stores the key
  prefix a block's keys share once rather than at every restart point. It
  needs `FormatVersion = 8`, which is not the default, and files written that
  way need RocksDb 11.10 or later to read.
- **`DbOptions.BlobFileWritableFileMaxBufferSize`**, a write buffer size for
  blob files separate from `WritableFileMaxBufferSize`.
- **`DbOptions.PeriodicCompactionPhaseRecoveryPercent`** (experimental in
  RocksDb), which spreads out periodic compactions across databases configured
  alike so they stop arriving in a herd. RocksDb recommends 33.
- **`rocksdb.num-unscheduled-compactions`** in `RocksDbMetrics`: compactions
  queued but not yet given to a background thread.

- **`ContainsKey`**, an exact existence check, on `RocksDb`, `TransactionDb`
  and `Transaction`. `KeyMayExist` consults only the bloom filters and can
  answer yes for an absent key; this is a real read, so it is always right,
  and it reads through a pinned slice so the value is never copied. Unlike a
  `Get` whose result is thrown away, it allocates nothing, and a failed read
  throws rather than reporting the key absent.
- **`TryGet<T>` with a `ValueDecoder<T>`**, which decodes a value in place
  instead of copying it into an array first, on the same three types. A
  `static` lambda allocates nothing, so reading a counter or a fixed-size
  struct costs no allocation at all. An overload passes state to the decoder,
  such as serializer options, without a closure. The span the decoder gets is
  valid only until it returns; an exception from it reaches the caller after
  the value has been released.

## 11.8.1.3

Same RocksDb version, so nothing here breaks source or binary compatibility.
Everything below is either additive or internal, which is what a revision bump
is allowed to be.

### Added

- **Statistics as `System.Diagnostics.Metrics` instruments.**
  `RocksDbMetrics.Register(db)` exports every ticker and histogram, under
  RocksDb's own names such as `rocksdb.block.cache.miss`, plus the properties
  operators usually watch, on a meter called `RocksDb.Net` tagged `db.name`.
  OpenTelemetry, Prometheus exporters and `dotnet-counters` read them directly.
  Everything is observable, so nothing is read until a collector asks; the
  property gauges need no statistics at all. A collection that races the
  database closing either completes first or reports nothing. The names come
  from RocksDb's `monitoring/statistics.cc` through the generator, so they
  follow RocksDb version bumps.
- **RocksDb's info log through `Microsoft.Extensions.Logging`.**
  `DbOptions.UseLogging(loggerFactory)`, or `MicrosoftExtensionsLogger`
  directly, sends the log to an `ILogger` with RocksDb's levels mapped onto
  `LogLevel`. The package now depends on
  `Microsoft.Extensions.Logging.Abstractions` 8.0, its first dependency beyond
  the native runtimes; it is held at the lowest version every target framework
  accepts. RocksDb writes several hundred lines at `Information` each time a
  database opens, so keep the `RocksDb` category at `Warning` in production.
- **Span forms of the merge operator and compaction filter.**
  `MergeOperator.FullMerge` and `PartialMerge` gain overloads that read the
  operands in place, through the new `MergeOperands` `ref struct`, and write
  the result into an `IBufferWriter<byte>`; `CompactionFilter.Filter` gains
  one that writes a replacement value the same way. An operator written
  against them merges without allocating: on reads that each resolve ten
  operands, 31 KB against 477 KB for the same operator written against the
  arrays. The array forms remain and are what the span forms call by default,
  so existing operators and filters behave exactly as before. They are now
  virtual rather than abstract, so a new one can override only the span form;
  one that overrides neither fails its merges, or keeps every entry, with the
  reason reported through `RocksDbCallbacks.UnhandledException`.
- **`OpenAsSecondary` and `OpenWithTtl` with column families.** A database
  with column families could not be opened as a secondary or as a TTL database
  at all, since both opened only the default family and RocksDb refuses an open
  that omits one. The TTL overload takes a TTL per family. The four
  column-family opens now share one implementation.
- **`TransactionDb` catches up with `RocksDb`:** `MultiGet` with the same three
  overloads, `Flush` of a chosen set of column families, and `CreateCheckpoint`.
  `Transaction` gains `PutLogData`, for marking a transaction in the WAL for a
  change-data-capture reader, and `RebuildFromWriteBatch` for either kind of
  batch.
- **Per-key protection for write batches.** `WriteBatch(int, int)` and a new
  `WriteBatchWithIndex` constructor take `protectionBytesPerKey`, which keeps a
  checksum for every entry so corruption between building a batch and writing
  it is caught. The batch's maximum size is deliberately not offered: RocksDb
  enforces it by failing the write, and the C API discards that failure.
- **`WriteBatchWithIndex.GetPinnedFromBatchAndDb`**, the copy-free counterpart
  of `GetFromBatchAndDb`.
- **Tuning options:** `SetCompressionPerLevel`; `SetCompressionOptions` and
  `SetBottommostCompressionOptions`, which set the compression level, the one
  setting the individual properties did not reach; the bottommost dictionary
  training and buffer limits; `SetColumnFamilyPaths`;
  `SetMaxBytesForLevelMultiplierAdditional`; `RateLimiter.CreateAutoTuned` and
  `RateLimiter.Create` with a `RateLimiterMode`; and
  `WriteOptions.MemtableInsertHintPerBatch`.
- **`SstFileWriter.DeleteRange`**, so an ingested file can delete a range.
- **`OptimisticTransactionDb`.** A database whose transactions detect conflicts
  at commit instead of locking. `TransactionDb` locks every key as it is
  written and holds it until the transaction ends, so a second writer waits for
  the lock timeout and then fails; it also keeps a lock manager and can
  deadlock. This takes no locks at all — `Commit` checks that nothing the
  transaction read or wrote has changed, and fails if it has. That is the right
  trade where conflicts are rare and the wrong one under real contention, so a
  caller has to be ready to retry: a failed commit means someone else got there
  first. Comes with `OptimisticTransactionDbOptions`, `OptimisticTransactionOptions`,
  `OccLockBuckets` for sharing a bucket set between databases, and the
  `OccValidationPolicy` enum pinned against the native values. The underlying
  non-transactional database is deliberately not exposed: its handle has to be
  released with `close_base_db` rather than `rocksdb_close`, so surfacing it as
  a `RocksDb` would hand callers an object whose disposal closes the real
  database.
- **Batched and copy-free reads on `Transaction`.** `MultiGet` reads a set of
  keys in one native call instead of one per key, with the same column-family
  overloads `RocksDb` has, including one family per key. `MultiGetForUpdate`
  does the same and locks every key it read — the more useful half, since a
  transaction reading a set of keys it means to write is exactly what conflict
  detection is for, and locking them one at a time is the slowest way to do it.
  Its locks are always exclusive, because the C API's batched form takes no
  shared-lock flag. `GetPinned` and `GetPinnedForUpdate` return a
  `PinnableSlice` rather than copying, matching the database's own.
- **Two-phase commit on `Transaction`.** `Prepare` makes a transaction's writes
  durable without committing them, `Name` identifies it, and
  `TransactionDb.GetPreparedTransactions` hands back the transactions that were
  prepared but never resolved so a reopened database can commit or roll each one
  back. The distributed-commit use is the obvious one, but the property that
  matters more often is recovery: before this, a transaction interrupted by a
  crash was simply gone, with nothing to enumerate and no way to resume it. A
  recovered transaction still holds its locks, so it has to be resolved rather
  than merely disposed.

### Fixed

- **`TransactionDb` and `OptimisticTransactionDb` listed the default column
  family but could not resolve it.** `ColumnFamilyNames` reported `default` and
  `GetColumnFamily("default")` threw `KeyNotFoundException` — with a message
  that listed it among the known families. Both now resolve it on demand, as
  `RocksDb` already did, and both gained `GetDefaultColumnFamily`. The handle is
  only reachable through the underlying non-transactional database, so this
  takes a base-database wrapper and releases it with `close_base_db`, which
  frees that wrapper alone and leaves the database open.
- **`DropColumnFamily` left the dropped name registered.** The family was gone
  from the database but stayed in `ColumnFamilyNames`, and `GetColumnFamily`
  went on handing out a handle for it, so the listing and the lookup both
  disagreed with the database. Worse, the name could never be used again:
  creating a family with it threw a duplicate-key `ArgumentException` out of a
  private dictionary, which is not something a caller could have acted on. The
  drop now deregisters the name, so it is absent from the listing, absent from
  the lookup, and free to reuse. Note that reading through a handle to a
  dropped family still succeeds — RocksDb keeps the data alive until the last
  handle to it is destroyed, and that is unchanged.
- **Disposed snapshots stayed referenced until the database closed.** Each
  snapshot was registered with its database twice, once by its constructor and
  once by `NewSnapshot`, and disposal removed one of the two entries. A
  long-lived database that took snapshots routinely kept every one it had ever
  taken. Registration now ignores a repeat.
- **The column family registry was not thread-safe.** It was a bare dictionary
  that creating or dropping a family wrote while lookups and
  `ColumnFamilyNames` on other threads read it, which a dictionary does not
  support. It is now locked, on all three database types, and the default
  family is resolved once even when several threads ask for it first at the
  same time.
- **A disposed column family handle was handed out again.** Disposing the
  handle `GetDefaultColumnFamily` or `GetColumnFamily` returned left the
  disposed object cached, so every later lookup returned it. The default family
  is now resolved again instead. A named family cannot be reopened by name, so
  looking one up after its handle was disposed throws `ObjectDisposedException`
  naming the family, at the lookup rather than at the next use. That includes
  `TryGetColumnFamily`, which used to return `true` with the disposed handle:
  code that called it after disposing the handle now gets the exception from
  the lookup instead of from its first use of the result.
- **A transaction kept every iterator it had ever opened.** Disposed iterators
  were dropped from its list only at commit or rollback. They are now pruned as
  the list grows.
- **A native value leaked if copying it threw.** The reads freed the value
  after copying it, so a value over 2 GB or an out-of-memory failure during the
  copy leaked it, and in `MultiGet` every value after it too. The free is now in
  a `finally`, and the batched reads free every value and error string before
  rethrowing.
- **Event listener status messages were decoded as ANSI.** On Windows that
  means the system code page, which garbled any non-ASCII character, such as one
  in a database path. They are UTF-8, like every other string RocksDb returns.
- **Column family options could be destroyed under a live database.** The
  database held the options it was opened with, but not the options of its
  column families, which keep calling the comparator, merge operator and
  compaction filter those options own. Disposing the options passed to
  `CreateColumnFamily`, which a `using` block does, destroyed a comparator the
  column family went on calling. `TransactionDb` and `OptimisticTransactionDb`
  did not even keep a reference to their descriptors, so an abandoned
  descriptor's finalizer did the same. All three now keep every column family's
  options alive until they close. A disposal asked for in the meantime is
  deferred and then performed; options you did not dispose are left alone, so
  they can still be handed to the next database.
- **Disposing something an iterator or read options still read through freed
  it.** An iterator's `ReadOptions`, the indexed write batch under an overlay
  iterator, and a snapshot attached with `ReadOptions.SetSnapshot` were each
  released immediately when disposed, though the native iterator or options
  still pointed into them. Those disposals are now deferred until the reader
  lets go. Closing a database still releases its snapshots, whatever holds them.
- **An options object or batch could be finalized during the call it was passed
  to.** Native calls read the wrapper's handle and nothing kept the wrapper
  itself reachable afterwards, so in `db.Put(k, v, new WriteOptions { Sync =
  true })` a collection on another thread could finalize the options and
  destroy the native struct while RocksDb was still using it. About a hundred
  calls across the library now keep their arguments alive until they return,
  and a test scans the sources so a new call cannot leave one out.
- **`GetAggregatedPropertyInt` threw if a column family was dropped while it
  summed.** It read the family names first and looked each one up after, so a
  family dropped in between threw `KeyNotFoundException`. A dropped family is
  now left out of the sum.
- **Disposal is now documented as the exception to thread safety.** Disposing
  a database while another thread is inside a call on it is an access violation,
  not an `ObjectDisposedException`. That was always so; the class documentation
  said every operation was safe to call concurrently, and now says which is not.

### Changed

- **The README no longer claims full C API coverage.** Every function in
  `c.h` is bound, but about 220 of them are not reachable from the managed API,
  nearly all on purpose. The API reference now lists those groups and why,
  including two that would have silently done nothing if wrapped:
  `DeleteRange` on an indexed batch, which RocksDb does not support, and a
  batch size cap, whose failures the C API discards.
- **A symbols package is published alongside the package**, with Source Link,
  so stepping into the library from a debugger shows its source at the commit
  that was built rather than a decompilation. CI builds are deterministic.
- **Packing checks compatibility with the last release.** Package validation
  compares every target framework against the version in
  `PackageValidationBaselineVersion` and fails the pack on a source or binary
  break, which is what this changelog promises a revision bump never contains.
  It lapses on its own when the RocksDb version changes, which is when breaking
  changes are allowed. Everything merged since 11.8.1.2 passes it.
- **The read path copies and allocates less.** Measured with the medium job
  on the benchmark suites, against the previous revision:
  - `Get` reads through a pinned slice instead of `rocksdb_get`, which is a
    pinned read underneath that copied the value twice before the wrapper
    copied it a third time. About 9% faster on 16 KB values and 5% on 1 KB.
    The same goes for `GetString`, which also decodes straight from the
    pinned value, and for the reads on `Transaction` and `TransactionDb`.
  - The string overloads encode into a pooled buffer instead of a new array
    per key and value. `Put(string, string)` went from 164 KB allocated per
    thousand calls to nothing, and `GetString` allocates only the strings it
    returns.
  - The batched reads copy their keys into one native block instead of pinning
    each with a `GCHandle` and allocating five arrays, and `MultiGet` from a
    single family goes through RocksDb's batched read. About 6% faster and
    15% less allocation on 128 keys; `MultiGetPinned` allocates 25% less.
  - Every pinned value, iterator and snapshot registers with its database, and
    that registration is now a linked list rather than a `List`, so disposing
    one is constant time however many are open. A batch of 2,000 pinned values
    disposed in read order is 12% faster and allocates 25% less.
  - `PinnableSlice.Value` and `Length` read the pointer and length once
    instead of crossing into native code on every access.
  - The iterator's `IsValid`, `Key` and `Value`, and `WriteBatch.Count` and
    its data accessor, skip the GC transition. They only return state the
    native object already holds. The three iterator accessors together cost
    about 20% less, but that is a nanosecond and a half per entry against the
    hundred-odd a step of a scan costs in RocksDb itself, so a full scan does
    not measurably change. The set is a short allowlist in the generator,
    pinned by a test, because a function on it that blocked or called back
    into managed code would be undefined behaviour rather than a slow call.
  - Merge operator and compaction filter results go back to RocksDb through a
    per-thread native buffer that is reused, rather than a fresh
    `AllocHGlobal` per merge or changed value, and the compaction filter no
    longer touches two `ConcurrentDictionary` instances on every key it sees.
    About 10% faster on reads resolving merges through an operator written
    against the arrays.

## 11.8.1.2

Same RocksDb version, so nothing here breaks source or binary compatibility.
Everything below is either additive or internal, which is what a revision bump
is allowed to be.

### Added

- **NativeAOT and trimming are supported, and verified rather than claimed.**
  `IsAotCompatible` is set on the library, which implies `IsTrimmable` and turns
  on both analysers for all three target frameworks. CI publishes two samples
  with `PublishAot=true` and runs them — one of them driving a managed merge
  operator through a function pointer — because the analysers cannot see a
  native library that fails to load beside an AOT-published executable, or a
  callback that faults once the runtime is gone.
- **`EventListener.Subscribed`** narrows which of the ten events a listener is
  told about, as `EventKinds` flags. The default is every event, so an existing
  listener behaves exactly as before and cannot go silent by forgetting to
  declare something it overrode. Narrowing is an optimisation: what it saves is
  constructing the job-info object an event carries, which the benchmarks put at
  roughly half the allocation of a listener taking five events.
- **`LoadedOptions.LoadLatest`** reads the `OPTIONS-` file RocksDb writes into a
  database directory and hands back the options it was last opened with, with
  each column family's options separately. For reopening a database you did not
  configure, where the alternative is to guess. Note the split: RocksDb builds
  the database options from the file's DBOptions plus *default* column family
  options, so a column-family setting — the write buffer size, compression, the
  comparator — reads back as its default from `DatabaseOptions` and is only
  correct in `ColumnFamilyOptions`.
- **`MemoryConsumers` and `ApproximateMemoryUsage`** take one memory snapshot
  spanning several databases and several caches at once. Only the aggregation is
  new: the individual figures are already reachable through `Cache.Usage` and
  property reads, and for a single database those remain the simpler answer.
- **A benchmark project**, `RocksDb.Net.Benchmarks`, deliberately outside the
  solution so the ordinary build does not pay for it. Not a CI gate: hosted
  runners are too noisy for a throughput threshold, and a performance gate that
  fails at random gets disabled and then discredits the checks that matter. Run
  on demand, with results committed next to the machine and version they came
  from.

### Fixed

- **The native library resolver mishandled a single-file or AOT publish.**
  `Assembly.Location` returns an empty string for an assembly embedded in one,
  and the code survived only because asking for the directory of an empty path
  returns null and fell through to `AppContext.BaseDirectory` — correct by
  accident. Now handled deliberately. This is the path AOT actually takes: the
  native library lands beside the executable rather than under `runtimes/`.

### Changed

- **Callbacks reach managed code through `[UnmanagedCallersOnly]` function
  pointers instead of marshalled delegates.** All 38
  `Marshal.GetFunctionPointerForDelegate` sites are gone, along with the
  delegate types and the fields that existed only to keep them alive. What
  RocksDb receives is now the address of the method rather than of a
  runtime-generated thunk. Measured at about 6% on a comparator-heavy read
  workload, with no change in allocation; the larger reason is that it was the
  main obstacle to `PublishAot`.
- **`EventListener` no longer uses reflection** to work out which events a
  subclass wants. `GetMethod` by name on a runtime-known type is the shape trim
  and AOT analysers object to, and it was the last reflection in the library.
- **`Logger`'s message length is `nuint` rather than `uint`**, matching the
  `size_t` the native callback passes. Latent rather than a live defect — it is
  the last parameter, register-passed on every 64-bit target and genuinely four
  bytes on win-x86 — but free to correct while the signature was being
  rewritten.

## 11.8.1.1

Upgrades the native library from RocksDb 11.1.2 to 11.8.1, which added 697 exported C functions and removed one, taking the total from 1,049 to 1,745. The wrapper exposes them.

### Breaking changes

Only members that existed in 11.1.2.1 are listed. A type or shape decision taken while 11.8.1 was in development is not a breaking change for anyone upgrading — it is new API, and it is described under Added instead. Nine rows here previously described migrations for members that never shipped, including an instruction to remove `(nuint)` casts when 11.1.2.1 had no public `nuint` members at all.

| Change | Migration |
| -------- | ----------- |
| Removed 11 of the 12 deprecated fluent setters on `DbOptions` | Use the properties they were marked obsolete in favour of, for example `opts.MergeOperator = x` instead of `opts.SetMergeOperator(x)`. The twelfth, `AddEventListener`, is *not* removed: its obsolete message pointed at the `EventListener` property, and that property is the thing that went (see below), so `AddEventListener` is the recommended API now rather than the deprecated one |
| `CompactionReason`, `FlushReason`, `BackgroundErrorReason` and `WriteStallCondition` now carry the values RocksDb actually uses | The old values were wrong, so code branching on them was already taking the wrong branch. Re-check any `switch` or comparison on these. Members that named a reason RocksDb does not have are gone: `CompactionReason.UniversalSizeEnumeration`, `FIFOFillCache`, `ChangeLevel`, `ForcedTtl`, `ExternalSstIngestionJob`, `BottommostLevel` (now `BottommostFiles`), `FlushReason.CheckPoint`, `TableMetaWrite`, `BufferLimit`, `SleepInterval`, `BackgroundErrorReason.FlushNoSpace`, `CompactionNoSpace` |
| The four enums above no longer have an explicit `uint`/`int` backing type | They are plain `int`-backed enums now, matching the native declarations. Casts to `uint` need to become casts to `int` |
| `RocksDbHandle.DisposeHandle` and `DisposeUnmanagedResources` are `protected` instead of `public` | Nothing outside the type called them. `DisposeHandle` destroyed the native object without marking the instance disposed, so calling it and then disposing normally freed the same pointer twice, and it was the most `Dispose`-looking member in IntelliSense. Subclasses declare their override `protected`; callers use `Dispose()` |
| `CompactRangeOptions.BottommostLevelCompaction` is the `BottommostLevelCompaction` enum instead of `bool` | `true` selected the native default rather than "include", and `Force` could not be reached at all. `= true` becomes `= BottommostLevelCompaction.Force` if you meant to force it, or delete the line if you did not. The property now has a getter |
| `RocksDb.GetColumnFamily` throws `KeyNotFoundException` for an unknown name instead of returning null | It was declared non-nullable and returned `null!`, so the mistake surfaced as a `NullReferenceException` elsewhere. Use the new `TryGetColumnFamily` where absence is expected |
| `CompactionJobInfo.InputRecords` and `OutputRecords` are `ulong` instead of `uint` | Native reports them as 64-bit, so the old type wrapped silently past 4.29 billion records |
| `WriteBatchWithIndex.DeleteRange` is removed, both overloads | RocksDb does not support it on an indexed batch: the native call returns `NotSupported` for every argument and the C API discards that status, so the method queued nothing and reported success. It threw for a while before being removed; a compile error is earlier than a runtime one. Use `WriteBatch.DeleteRange` |
| `MergeOperator.FullMerge` and `PartialMerge` change signature | `operands` is `IReadOnlyList<byte[]>` instead of `IEnumerable<byte[]>`, so an override's parameter type changes, and indexing no longer needs the sequence materialised. `newValue` is `out byte[]?` instead of `out byte[]`: an implementation returning `false` has no value to give, and the sibling callback `CompactionFilter.Filter` already declared its slot nullable. A base `PartialMerge` that declined wrote an empty array, indistinguishable from a merge that produced no bytes, and now writes null |
| The callback delegate types on `EventListener` and `Logger` are private | Interop wiring, never callable by a consumer. `WalFilter` already kept its equivalents private |
| `ReadOptions.ReadTier` is now the `ReadTier` enum instead of `int` | `opts.ReadTier = 1` becomes `opts.ReadTier = ReadTier.BlockCache`. The numeric values are unchanged. Members are `All`, `BlockCache`, `Persisted` and `Memtable`, without repeating the type name |
| The pinning helpers on `RocksDbHandle` are `protected` instead of `public` | They are implementation details of the callback pattern. Subclasses can still call them; nothing else needed to |
| `ObjectExtensions.CheckIfMethodOverridden` is `internal` instead of `public` | A reflection helper for listener wiring, in a namespace consumers had no reason to import |
| `RocksDb.FlushWal` requires the `sync` argument | It defaulted to `false` while the new `TransactionDb.FlushWal` would have defaulted to `true`, so the same call would have meant different durability depending on the type. Pass `sync: false` or `sync: true` explicitly |
| `DbOptions.EventListener` and `EventListeners` are replaced by `AddEventListener` and `AddEventListeners` | The properties accumulated rather than replaced: assigning twice installed two listeners with no way to remove either. RocksDb cannot remove a listener, so the behaviour is unchanged; only the spelling is, to one that does not read like an assignment. `options.EventListener = x` becomes `options.AddEventListener(x)` |
| Removed `CompactionFilter.IgnoreSnapshots` | RocksDb deprecated it, always ignores snapshots for compaction filters, and fails table file creation if a filter reports `false`. The only value it accepted was the one already in effect. Delete the line |
| Removed `FilterPolicy.CreateBloom` | It was the same policy as `CreateBloomFull`, not a legacy format: RocksDb stopped honouring the parameter that chose between them in 7.0, and the two produce the same policy name and byte-identical files. Use `CreateBloomFull` |
| `CompactRangeOptions.MaxSubcompactions` is `uint` instead of `int` | It is `uint32_t` in RocksDb and `CompactFilesOptions.MaxSubcompactions` was already `uint`, so the same setting had two types in sibling classes and a negative value arrived as an enormous one. (`TargetPathId` is also `uint`, but it is new in this release rather than changed) |
| `DbOptions.EnableBlobGc` is renamed `EnableBlobGarbageCollection` | The abbreviation meant one concept had two spellings depending on the type it was reached through: the per-compaction overrides on `CompactRangeOptions` already used the full names, which is also what RocksDb calls them. The sibling settings `BlobGarbageCollectionAgeCutoff` and `BlobGarbageCollectionForceThreshold` are new in this release, not renames |

The removed `DbOptions` setters were the `rocksdb-sharp` compatibility surface. All 12 had carried an `[Obsolete]` warning naming their replacement since before 11.1.2.1; the one that stayed, `AddEventListener`, is no longer obsolete because what it was deprecated in favour of is what went instead.

### Fixed

Found by an independent pre-release review before the release was cut. All of them predate this release.

- **Four event-listener enums did not match the native values.** `CompactionReason`, `FlushReason` and `BackgroundErrorReason` were shifted from the third member onward and carried several names that do not exist in RocksDb, so a manual compaction was reported as `FilesMarkedForCompaction` and an explicit flush as `WriteBufferManager`. Worst of the four, `WriteStallCondition` was inverted: RocksDb declares `kDelayed, kStopped, kNormal` in that order, because it adds new conditions before `kNormal`, so the onset of a write stall was reported as `Normal` and recovery as `Stopped`. Any application reacting to stalls acted on the opposite signal. The enums now match RocksDb 11.8.1 exactly and the tests assert every member against the header rather than spot-checking the wrapper's own numbers.
- **A `MergeOperator` that did not override `PartialMerge` terminated the process on flush.** RocksDb invokes the partial-merge slot through an unchecked function pointer, unlike the delete-value slot beside it, and reaches it on any flush or non-bottommost compaction that collapses two or more operands for one key. The wrapper installed a null pointer whenever the method was not overridden. The slot is now always installed; the base implementation returns false, which tells RocksDb to keep the operands and merge them later. Same defect class as the `EventListener` null callbacks.
- **Three functions returning a struct by value were declared as returning a pointer.** `rocksdb_iter_key_slice`, `rocksdb_iter_value_slice` and `rocksdb_iter_timestamp_slice` return a 16-byte `rocksdb_slice_t`, which Windows x64 returns through a hidden pointer argument. Calling one would have written over the iterator and read the wrong register as its argument. Nothing in the wrapper called them yet.
- **Four functions returning C `bool` were declared as returning a pointer-sized integer**, which reads register bits no ABI requires the callee to define, so a false result could read as true. Seven `bool` parameters had the same declaration. Nothing in the wrapper called them yet.
- **Pointer-to-array parameters were declared as untyped integers** in thirteen functions, including `rocksdb_open_column_families` and `rocksdb_multi_get_cf`. These worked, because a pointer is a pointer, but the declaration gave no protection against passing the wrong thing.
- **Merge operands were unusable on 32-bit.** The operand lengths are a `size_t` array, but the wrapper read each element as 64 bits, so on win-x86 every index after the first came from the wrong offset and the last read ran past the end of the array. Multi-operand merges failed or returned wrong data.
- **`RocksDb.WaitForCompact` disposed the options it was given.** A caller reusing a `WaitForCompactOptions` passed a zero handle into native code on the second call.
- **Documented that `GetUpdatesSince` is inclusive** of the sequence number given. Passing `LatestSequenceNumber` replays the write that produced it, which is an easy off-by-one for a consumer resuming from a checkpoint. The parameter now says to pass one more than the last sequence consumed.
- **`MultiGet` leaked on the error path.** It threw on the first failing key, which left the values and error messages RocksDb had allocated for every later key unfreed. All of them are now released before the exception is raised.
- **Compaction and sub-compaction status strings leaked.** RocksDb allocates them with `strdup`, and the wrapper copied them without freeing. One string per failing compaction.
- **Disposing a database before an iterator, snapshot or column family handle taken from it crashed the process.** RocksDb requires those to be destroyed first, because their native destructors reach into database internals, and `rocksdb_release_snapshot` dereferences the database pointer with no null check. Nothing enforced the order, so forgetting to dispose one turned into a null dereference on the finalizer thread, where it cannot be caught. Each now holds its parent, so the parent cannot be finalized first, and skips its native release when the parent has already been closed. Forgetting to dispose leaks instead of terminating.
- **An iterator did not keep its `ReadOptions` alive.** RocksDb stores an iterate bound as a pointer into the options struct and copies the options by value when creating the iterator, so a live iterator dereferences that address on every seek. Writing `db.NewIterator(new ReadOptions().SetIterateUpperBound(key))`, which is the natural way to write it, left the options unreachable immediately and the iterator reading freed memory after the next collection. This does not make disposing the options early safe; nothing can.
- **A column family created after open could not be looked up by name.** Only families passed to `Open` were registered, so `GetColumnFamily` did not see one from `CreateColumnFamily`, and the handle was not disposed with the database either.
- **`GetDefaultColumnFamily` leaked a wrapper on every call.** Each call allocated a fresh native handle wrapper that nothing freed. One instance is now cached per database.
- **`WriteBatchWithIndex.DeleteRange` silently did nothing.** RocksDb returns `NotSupported` from it unconditionally and marks the three C entry points "DO NOT USE - not yet supported", and the C API discards the status. The method is removed instead of dropping a range delete the caller believes succeeded. Harmless until now only because an indexed batch cannot yet be applied to a database.
- **Null arguments reached native code.** A null column family handle was dereferenced without a check in twenty-nine methods, and a null string was marshalled through as a null `const char*` into a `std::string` constructor, which is undefined behaviour and in practice a crash. Some methods guarded and comparable ones did not.

Found earlier in the 11.8.1 work:

- **`ReadOptions.SetIterateUpperBound` and `SetIterateLowerBound` passed unpinned managed memory to RocksDb**, which stores the bound by reference and dereferences it on every seek. The key is now copied into unmanaged memory owned by the `ReadOptions`, so callers no longer have to keep their buffer alive, which was not expressible anyway.
- **Managed exceptions escaping into native code terminated the process.** All callbacks now contain their own exceptions and report them through the new `RocksDbCallbacks.UnhandledException` event. Each degrades to the outcome that cannot lose data; `Comparator.Compare` is the exception and fails fast, since any invented ordering would corrupt the database.
- **`EventListener` installed null callbacks for methods a subclass did not override**, and RocksDb invokes all ten without a null check, so any listener that overrode only the events it cared about crashed the process.
- **Restoring a backup by id could not have worked.** A code generator gap mapped a by-value `const uint32_t` to an untyped `nint`, so the id was passed as a pointer.

A second independent review, run against the release candidate, found nine more. These are in code this release introduces, so nothing shipped with them, but they are the defects the first pass missed and the reasoning is worth keeping.

- **A database did not hold the options it consumed.** `Open` disposed them after `rocksdb_close`, which is the right order, but took no hold — and a plain reference stops collection, not finalization. Since .NET orders finalizers arbitrarily and a `DbOptions` is necessarily allocated before the database it opens, an abandoned database could have its options finalized first, destroying the comparator, env and compaction filter that `rocksdb_close` then dereferences while flushing and deleting files.
- **`SstFileWriter` retained nothing, and said so.** RocksDb keeps the comparator and the env out of the options it is given, by raw pointer, and reads both on every add and on finish. The documentation stated the opposite — that neither argument was retained and the caller could dispose them once the writer existed — so following it destroyed the comparator under a live writer.
- **`DbOptions` cleared a `ConcurrentBag` while being finalized.** Clearing one reads a `ThreadLocal`, which is itself finalizable and may already be gone, and the resulting `ObjectDisposedException` was unhandled: the finalizer path that the holds exist to make safe was the path that crashed the process. The clear was redundant.
- **`Logger` unpinned unconditionally from a path the finalizer reaches**, and unpinning something never pinned throws. A derived constructor that throws on the way to `base(...)` leaves a finalizable object no constructor ran on, so this killed the process arbitrarily later than the `catch` that appeared to handle the failed construction.
- **`CompactionFilterFactory` handed RocksDb a filter with no exclusivity check.** RocksDb wraps what `CreateFilter` returns in a fresh `std::unique_ptr` per call, so a factory caching one instance had it deleted twice. Reusing one is now a named `InvalidOperationException` rather than heap corruption on a compaction thread.
- **`Checkpoint` did not register its database as its parent**, the only database-derived handle that did not, so using one after its database closed read freed memory where every sibling type throws `ObjectDisposedException`.
- **`CreateNewBackup` let its options be collected mid-backup.** Only the handle was read, so a caller passing a temporary — the natural shape for options configuring one backup — left it collectable while RocksDb held a reference to the native struct, and the `GCHandle`s behind the progress and exclude-files callbacks, for the whole copy.
- **`DbOptions.RateLimiter` registered a hold it should not have.** RocksDb copies the `shared_ptr`, so closing the first database disposed a limiter the caller still held — for an object whose purpose is to be one process-wide I/O budget shared across databases. The same defect the blob cache had.
- **`GetDefaultColumnFamily` leaked one wrapper struct per database.** The native call allocates a fresh handle and marks it immortal; destroy honours that by freeing only the wrapper, so destroying is safe and required.
- **`RocksDb.GetPropertyInt` passed its name to RocksDb unguarded**, so a null reached a `std::string` constructor. It was the only property reader without the check.

### Added

Full coverage of the RocksDb 11.8.1 additions. Highlights:

- **Options**: about 70 new `DbOptions` properties, plus new members on `ReadOptions`, `WriteOptions`, `FlushOptions`, `BlockBasedTableOptions`, `EnvOptions`, `IngestExternalFileOptions`, `CompactRangeOptions` and `WaitForCompactOptions`. Many settings that were previously write-only are now readable.
- **`TableProperties` and `CompactionJobStats`**, with the event-listener records extended to carry them along with job, thread and column family identity, per-file details and blob file information.
- **Backups**: `BackupEngineOptions`, `CreateBackupOptions` with progress and exclude-files callbacks, `RestoreOptions`, application metadata, `StopBackup`, `VerifyBackup` and restore by id.
- **New operations**: `CompactFiles`, `GetLiveFilesStorageInfo`, `PauseBackgroundWork` and `ContinueBackgroundWork`, `VerifyChecksum`, `VerifyFileChecksums`, `SetDbOptions`, and `ApproximateSizes` with `SizeApproximationOptions`.
- **NativeAOT and trimming are supported and verified.** `IsAotCompatible` is set on the library, which turns on the trim and AOT analysers, and the last reflection in the library is gone: `EventListener` no longer detects overrides with `GetMethod`, and declares what it wants through the new `EventKinds` instead. CI publishes two samples with `PublishAot=true` and runs them, one of them driving a managed merge operator through a function pointer, because the analysers cannot see a native library that fails to load or a callback that faults once the runtime is gone.
- **`EventListener.Subscribed`** narrows which of the ten events a listener is told about, as `EventKinds` flags. The default is every event, so a listener that says nothing behaves exactly as before and cannot go silent by forgetting to declare something it overrode. Narrowing is an optimisation: what it saves is the construction of the job-info object an event carries, which the benchmarks put at about half the allocation of a listener that takes five events.
- **`RocksDb.GetAggregatedPropertyInt`** sums an integer property over every column family. `GetPropertyInt` reads the default family, so on a database with several it reported the default family's share of the estimated key count and silently omitted the rest. RocksDb has `GetAggregatedIntProperty` for exactly this and its C API does not export it, so the sum is done in the wrapper, over the families the database knows about now rather than the ones it was opened with. Null rather than a partial sum when a family has no value for the property.
- **Write-ahead log**: `GetSortedWalFiles`, `GetCurrentWalFile`, and `GetUpdatesSince` for replication and change-data-capture.
- **Callbacks**: `WalFilter` for rewriting or skipping records during recovery, and `ReadOptions.SetTableFilter` for skipping SST files during a read.
- **Integrated BlobDB**: `DbOptions.BlobCache`, the one blob binding the wrapper did not reach. Blobs live outside the SST files, so the block cache never holds them and every blob read went to the file system; a blob cache also keeps them from evicting the index and filter blocks. `PrepopulateBlobCache` was already wrapped and could not do anything without it, since there was no cache for a flush to put its blobs into. Everything else about BlobDB was already exposed and is now covered by tests that write past the threshold and check RocksDb separated the values out, rather than only round-tripping the settings.
- **Caches, partitioning and batch operations**: `LruCacheOptions` and `HyperClockCacheOptions` for controlling shard counts and entry sizing, plus `Cache.OccupancyCount` and `TableAddressCount`, which together with `Usage` give the average entry size a HyperClock cache wants configured. `SstPartitionerFactory` aligns SST boundaries with key prefixes, so prefix-scoped deletes and scans touch fewer files. `RocksDb.CreateColumnFamilies` creates several at once, and `NewIterators` opens one iterator per column family sharing a single consistent view, which separate calls cannot guarantee.
- **Assorted smaller additions**: the three block-based `PinningTier` settings, `SingleDelete` for keys written exactly once, `DbOptions.WithOptionsFromString` for RocksDb's own configuration syntax, `SetDbPaths` for spreading a database across directories with size targets, and `DisableManualCompaction` with its counterpart, which is narrower than pausing all background work and reversible unlike cancelling it. `CompactRangeOptions` gained `AllowWriteStall` and `TargetPathId`, and getters for four properties that were write-only.
- **Universal and FIFO compaction can now be tuned**: `UniversalCompactionOptions` and `FifoCompactionOptions`, with the `CompactionStopStyle` enum. Both styles were already selectable through `DbOptions.CompactionStyle` while none of their settings were reachable, so a caller could choose universal compaction and then tune none of what it exists to trade, or choose FIFO without being able to set the size bound that determines its retention.
- **Export and import a column family**: `Checkpoint.ExportColumnFamily` writes one family's live files to a directory, and `RocksDb.CreateColumnFamilyWithImport` creates a family from them in an already-open database. Unlike a checkpoint or a backup, which work on a whole database and produce something you open separately, this moves a single family into a running one. Same-process only: joining an export and an import across processes needs RocksDb's file-list builders, which are not wrapped.
- **`WriteBatch.Entries`** reads a batch back as puts, deletes, merges and log-data blobs with their column family ids. This completes the change-data-capture support: `GetUpdatesSince` already handed back a batch from the write-ahead log, and there was no way to see what was in it, so it could be replayed wholesale but not inspected, filtered or translated.
- **Resource governance**: `SstFileManager` caps how much disk space a database may use and rate-limits file deletion, so a full disk becomes a write error rather than whatever the filesystem does. `WriteBufferManager` bounds total memtable memory across column families and, if shared, across databases, which `WriteBufferSize` could not do because it bounds one memtable. Both attach through `DbOptions` and RocksDb takes a shared reference, so either may be disposed once assigned and shared between databases.
- **49 database options that were reachable from nowhere**, including `EnablePipelinedWrite`, `UnorderedWrite`, the soft and hard pending-compaction limits, `CompactionPri`, `OptimizeFiltersForHits`, `MaxSuccessiveMerges`, `StatisticsLevel`, `TrackAndVerifyWalsInManifest`, `InplaceUpdateSupport` and the blob garbage-collection knobs. Three new enums came with them: `CompactionPri`, `StatsLevel` and `PrepopulateBlobCache`.
- **`AddCompactOnDeletionCollector`** marks an SST file for compaction once it holds too many tombstones, which suits queue-like and time-to-live workloads that delete in bursts. This is the only table properties collector reachable from .NET: RocksDb's C API declares the factory type but offers no function that creates one, so user-defined collectors are impossible and `TableProperties.ReadableProperties` can never be populated.
- **`WriteBatchWithIndex` is usable**: `RocksDb.Write` accepts one, and `GetFromBatch`, `GetFromBatchAndDb` and `NewIteratorWithBase` read back through it. Read-your-own-writes is the reason the type exists, and until now it could be built and counted but never applied to a database or read from, while its own documentation pointed at a `Write` overload that did not accept it.
- **Perf context**: `PerfContext` exposes RocksDb's 83 per-operation counters, which answer where the time and I/O went inside one read, as opposed to the database-wide totals `EnableStatistics` already gave. Note the counters are thread-local, so an instance is bound to the thread that created it and throws if used from another. `PerfLevel` takes its values from RocksDb's C++ header rather than the stale constants in its C header, which name a different level for the same number.
- **Transactions**: `TransactionDb`, `Transaction`, `TransactionDbOptions` and `TransactionOptions`. Per-key locking, locking reads through `GetForUpdate`, snapshot-validated commits, savepoints, and iteration over the database overlaid with a transaction's own pending writes. The transaction snapshot, internal write batch and base database are deliberately left out: each returns a pointer to something the transaction still owns, so the obvious disposal would free it twice.
- **Per-read deadlines and limits**: `ReadOptions.Deadline` bounds an operation in wall-clock terms and `IoTimeout` bounds each file read within it, so a latency-sensitive service can stop a slow read instead of blocking a request thread. `MaxSkippableInternalKeys` stops a seek walking an unbounded number of tombstones. `BackgroundPurgeOnIteratorCleanup` moves file cleanup off the disposing thread. Note `Deadline` is a `DateTimeOffset`, because RocksDb takes an absolute time rather than a duration; `SetDeadlineAfter` expresses it as a timeout from now.
- **Batch reads across column families**: `MultiGet` gained an overload for a single column family and one taking parallel key and column-family lists, so several families can be read in one round trip. `MultiGetPinned` is the batched no-copy path.
- **Reads that avoid a copy**: `GetPinned` returns a `PinnableSlice` giving a `ReadOnlySpan<byte>` over the value with no managed copy, and none at all natively when it is served from the block cache. `TryGetInto` fills a caller-owned buffer instead, allocating nothing, and reports the length required when the buffer is too small. Every read previously copied twice.

### Changed

- The binding generator now fails rather than guessing when it meets a C type it has no mapping for. Every marshalling defect found in the generated file so far, including the three above and the four fixed earlier in this release, reached the output through a silent fallback to a pointer-sized integer.
- `RocksDbCallbacks.UnhandledException` now passes the wrapper instance that threw as the event sender, which was previously always null. The callback name does not identify it, so an application running several filters or listeners could not tell which one failed.
- Corrected the documentation on `DeleteFilesInRange`, which said it does not remove keys. It does: the keys in a deleted file are gone, with no tombstone. Level 0 files are never deleted, and a file only partly inside the range is left alone. Both now documented.
- Documented that `CancelAllBackgroundWork` is irreversible. Reads and `SetOptions` still work afterwards, but `Flush` fails with "Shutdown in progress". Use `PauseBackgroundWork` and `ContinueBackgroundWork` to suspend and resume.
- Documented the two conditions under which `SuggestCompactRange` does something. Auto compactions must be enabled, and only levels below the highest non-empty one are marked, so a database whose data is all in level 0 is unaffected.
- Tests run on Linux, Windows and macOS, and against net8.0, net9.0 and net10.0. Previously only Linux and only net10.0.
- The build is warning-free and CI enforces it with `-warnaserror`.
- Code coverage is collected and published as a build artifact.

## Earlier releases

See the [GitHub releases](https://github.com/zcsizmadia/RocksDb.Net/releases) for 11.1.2.1 and earlier.

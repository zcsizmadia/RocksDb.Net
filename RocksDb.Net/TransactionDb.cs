using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Text;

namespace RocksDbNet;

/// <summary>
/// A database that supports transactions with per-key locking and conflict
/// detection. Maps to <c>rocksdb_transactiondb_t</c>.
/// </summary>
/// <remarks>
/// <para>
/// Thread-safe except for disposal, as with <see cref="RocksDb"/>: dispose
/// only once nothing else is using the database or a transaction from it.
/// </para>
/// <para>
/// Every write takes locks, whether it goes through a
/// <see cref="Transaction"/> or straight through this object. A second writer
/// touching a locked key waits for the lock timeout and then fails, or fails at
/// once if deadlock detection spots a cycle.
/// </para>
/// <para>
/// This is a separate type from <see cref="RocksDb"/> rather than a subclass,
/// because RocksDb gives a transaction database a different native type with a
/// different close, and genuinely no compaction, ingestion, range deletion or
/// column family dropping. A subclass would inherit a dozen members that do not
/// exist here.
/// </para>
/// <para>
/// Like <see cref="RocksDb"/>, opening takes ownership of the
/// <see cref="DbOptions"/> and disposes it when the database closes. The
/// <see cref="TransactionDbOptions"/> are copied, so those may be disposed
/// immediately.
/// </para>
/// </remarks>
public sealed class TransactionDb : RocksDbHandle
{
    private static readonly ReadOptions _defaultReadOptions = new();
    private static readonly WriteOptions _defaultWriteOptions = new();
    private static readonly FlushOptions _defaultFlushOptions = new();

    private readonly ColumnFamilyRegistry _columnFamilies = new();
    private readonly DbOptions _ownedOptions;

    // The options of every column family, kept alive until the database has
    // closed. See ColumnFamilyOptionsKeepAlive.
    private readonly ColumnFamilyOptionsKeepAlive _columnFamilyOptions = new();

    private TransactionDb(nint handle, DbOptions options)
        : base(handle)
    {
        _ownedOptions = options;

        // A hold, not just a reference. The options are disposed after the
        // close below, because their sub-objects have to outlive the database
        // that calls them — but a plain reference only stops collection, not
        // finalization, and .NET orders finalizers arbitrarily. A DbOptions is
        // necessarily allocated before the database it opens, so on an
        // abandoned database the options could be finalized first: that
        // destroyed the options and released their comparator, env and
        // compaction filter, and then rocksdb_close dereferenced them while
        // flushing the memtable and deleting files. The hold makes the release
        // wait for whoever lets go last, which is what it is for.
        options.AddHolder();
    }

    private TransactionDb(nint handle, nint[] cfHandles, IReadOnlyList<ColumnFamilyDescriptor> descriptors, DbOptions options)
        : base(handle)
    {
        _ownedOptions = options;

        // A hold, not just a reference. The options are disposed after the
        // close below, because their sub-objects have to outlive the database
        // that calls them — but a plain reference only stops collection, not
        // finalization, and .NET orders finalizers arbitrarily. A DbOptions is
        // necessarily allocated before the database it opens, so on an
        // abandoned database the options could be finalized first: that
        // destroyed the options and released their comparator, env and
        // compaction filter, and then rocksdb_close dereferenced them while
        // flushing the memtable and deleting files. The hold makes the release
        // wait for whoever lets go last, which is what it is for.
        options.AddHolder();
        _columnFamilyOptions.Add(descriptors);

        for (int i = 0; i < cfHandles.Length; i++)
        {
            var cfh = new ColumnFamilyHandle(cfHandles[i]);
            cfh.SetParent(this);
            _columnFamilies.Set(descriptors[i].Name, cfh);
        }
    }

    // ── Open ─────────────────────────────────────────────────────────────────

    /// <summary>Opens, or creates, a transaction database at <paramref name="path"/>.</summary>
    public static TransactionDb Open(DbOptions options, TransactionDbOptions transactionDbOptions, string path)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(transactionDbOptions);
        ArgumentException.ThrowIfNullOrEmpty(path);

        nint err = default;
        nint handle = NativeMethods.rocksdb_transactiondb_open(
            options.Handle, transactionDbOptions.Handle, path, ref err);
        GC.KeepAlive(transactionDbOptions);
        NativeMethods.ThrowOnError(err);

        return new TransactionDb(handle, options);
    }

    /// <summary>
    /// Opens, or creates, a transaction database with the given column families.
    /// </summary>
    public static unsafe TransactionDb Open(
        DbOptions options,
        TransactionDbOptions transactionDbOptions,
        string path,
        IReadOnlyList<ColumnFamilyDescriptor> columnFamilies)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(transactionDbOptions);
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentNullException.ThrowIfNull(columnFamilies);

        if (columnFamilies.Count == 0)
        {
            throw new ArgumentException("At least one column family descriptor is required.", nameof(columnFamilies));
        }

        int count = columnFamilies.Count;
        nint[] cfOptions = [.. columnFamilies.Select(cf => cf.Options.Handle)];
        nint[] cfHandles = new nint[count];
        byte[][] nameBytes = [.. columnFamilies.Select(cf => Encoding.UTF8.GetBytes(cf.Name + '\0'))];

        nint handle;
        nint err = default;
        var pins = new GCHandle[count];
        var namePtrs = new byte*[count];

        try
        {
            for (int i = 0; i < count; i++)
            {
                pins[i] = GCHandle.Alloc(nameBytes[i], GCHandleType.Pinned);
                namePtrs[i] = (byte*)pins[i].AddrOfPinnedObject();
            }

            fixed (byte** names = namePtrs)
            fixed (nint* opts = cfOptions)
            fixed (nint* handles = cfHandles)
                handle = NativeMethods.rocksdb_transactiondb_open_column_families(
                    options.Handle, transactionDbOptions.Handle, path, count, names, opts, handles, ref err);
            GC.KeepAlive(transactionDbOptions);
        }
        finally
        {
            for (int i = 0; i < count; i++)
            {
                if (pins[i].IsAllocated)
                {
                    pins[i].Free();
                }
            }
        }

        NativeMethods.ThrowOnError(err);

        return new TransactionDb(handle, cfHandles, columnFamilies, options);
    }

    // ── Transactions ─────────────────────────────────────────────────────────

    /// <summary>Begins a transaction.</summary>
    /// <remarks>
    /// Dispose the returned transaction, whether or not it is committed.
    /// Committing and rolling back do not release it; they only decide what
    /// happens to its writes.
    /// </remarks>
    public Transaction BeginTransaction(
        WriteOptions? writeOptions = null, TransactionOptions? transactionOptions = null)
    {
        using TransactionOptions? owned = transactionOptions is null ? new TransactionOptions() : null;

        nint handle = NativeMethods.rocksdb_transaction_begin(
            Handle,
            (writeOptions ?? _defaultWriteOptions).Handle,
            (transactionOptions ?? owned!).Handle,
            nint.Zero);
        GC.KeepAlive(writeOptions);
        GC.KeepAlive(transactionOptions);

        return new Transaction(handle, this);
    }

    /// <summary>
    /// Returns the transactions that were prepared but never committed or
    /// rolled back, so that recovery can resolve them.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This is the other half of <see cref="Transaction.Prepare"/> and the
    /// reason to prepare at all. Reopening a database after a crash leaves any
    /// prepared transaction in place, still holding its locks; this is how a
    /// process finds them. Each carries the <see cref="Transaction.Name"/> it
    /// was prepared under, which is what lets a coordinator decide whether it
    /// should now commit or roll back.
    /// </para>
    /// <para>
    /// The returned transactions are owned by the caller: commit or roll each
    /// one back and then dispose it, exactly as for one from
    /// <see cref="BeginTransaction"/>. Leaving them undisposed keeps their keys
    /// locked against every other writer.
    /// </para>
    /// <para>
    /// A prepared transaction this process already holds is returned as the
    /// same <see cref="Transaction"/> object, whether it came from
    /// <see cref="BeginTransaction"/> or from an earlier call to this method.
    /// It is still one transaction, so it is resolved and disposed once.
    /// </para>
    /// <para>
    /// An empty list is the normal result. A database that was closed cleanly
    /// has nothing outstanding.
    /// </para>
    /// </remarks>
    public unsafe IReadOnlyList<Transaction> GetPreparedTransactions()
    {
        nuint count;
        nint* handles = NativeMethods.rocksdb_transactiondb_get_prepared_transactions(Handle, &count);

        if (handles is null || count == 0)
        {
            // RocksDb still allocates the array for an empty result, so it has
            // to be freed even when there is nothing in it.
            if (handles is not null)
            {
                NativeMethods.rocksdb_free((nint)handles);
            }

            return [];
        }

        try
        {
            var transactions = new List<Transaction>(checked((int)count));

            // Each handle is wrapped as it is read, so that a failure part-way
            // through still leaves the ones already wrapped owned by something
            // that will destroy them.
            for (nuint i = 0; i < count; i++)
            {
                // RocksDb hands back a new handle for every prepared transaction,
                // including ones a Transaction here already wraps: one prepared by
                // this process, or recovered by an earlier call. Wrapping that
                // handle as well would give the transaction two owners, and
                // destroying each deletes it, so the second was a double free.
                nint native = Transaction.NativeOf(handles[i]);
                Transaction? held = FindChild<Transaction>(t => t.Native == native);

                if (held is not null)
                {
                    // The duplicate handle is deliberately not freed. It is one
                    // pointer allocated with C++ new, and the C API's only call
                    // that frees it, rocksdb_transaction_destroy, deletes the
                    // transaction with it. rocksdb_free would be free() on memory
                    // from new. A pointer per held transaction per call is the
                    // cost, against heap corruption.
                    transactions.Add(held);
                    continue;
                }

                transactions.Add(new Transaction(handles[i], this));
            }

            return transactions;
        }
        finally
        {
            // The array is the caller's to free; the transactions in it are not
            // freed with it, which is why they are wrapped above.
            NativeMethods.rocksdb_free((nint)handles);
        }
    }

    // ── Reads and writes outside a transaction ───────────────────────────────

    /// <summary>Writes a key and value, taking the same locks a transaction would.</summary>
    public unsafe void Put(ReadOnlySpan<byte> key, ReadOnlySpan<byte> value, WriteOptions? options = null)
    {
        nint err = default;
        fixed (byte* k = key)
        fixed (byte* v = value)
            NativeMethods.rocksdb_transactiondb_put(Handle, (options ?? _defaultWriteOptions).Handle,
                k, (nuint)key.Length, v, (nuint)value.Length, ref err);
        GC.KeepAlive(options);
        NativeMethods.ThrowOnError(err);
    }

    /// <inheritdoc cref="Put(ReadOnlySpan{byte}, ReadOnlySpan{byte}, WriteOptions?)"/>
    public unsafe void Put(ReadOnlySpan<byte> key, ReadOnlySpan<byte> value, ColumnFamilyHandle cf, WriteOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(cf);

        nint err = default;
        fixed (byte* k = key)
        fixed (byte* v = value)
            NativeMethods.rocksdb_transactiondb_put_cf(Handle, (options ?? _defaultWriteOptions).Handle, cf.Handle,
                k, (nuint)key.Length, v, (nuint)value.Length, ref err);
        GC.KeepAlive(options);
        NativeMethods.ThrowOnError(err);
    }

    /// <summary>Writes a UTF-8 key and value.</summary>
    public void Put(string key, string value, WriteOptions? options = null)
    {
        using var utf8 = PooledUtf8.Encode(key, value);
        Put(utf8.First, utf8.Second, options);
    }

    /// <inheritdoc cref="Put(string, string, WriteOptions?)"/>
    public void Put(string key, string value, ColumnFamilyHandle cf, WriteOptions? options = null)
    {
        using var utf8 = PooledUtf8.Encode(key, value);
        Put(utf8.First, utf8.Second, cf, options);
    }

    /// <summary>Deletes a key.</summary>
    public unsafe void Delete(ReadOnlySpan<byte> key, WriteOptions? options = null)
    {
        nint err = default;
        fixed (byte* k = key)
            NativeMethods.rocksdb_transactiondb_delete(Handle, (options ?? _defaultWriteOptions).Handle,
                k, (nuint)key.Length, ref err);
        GC.KeepAlive(options);
        NativeMethods.ThrowOnError(err);
    }

    /// <inheritdoc cref="Delete(ReadOnlySpan{byte}, WriteOptions?)"/>
    public unsafe void Delete(ReadOnlySpan<byte> key, ColumnFamilyHandle cf, WriteOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(cf);

        nint err = default;
        fixed (byte* k = key)
            NativeMethods.rocksdb_transactiondb_delete_cf(Handle, (options ?? _defaultWriteOptions).Handle, cf.Handle,
                k, (nuint)key.Length, ref err);
        GC.KeepAlive(options);
        NativeMethods.ThrowOnError(err);
    }

    /// <inheritdoc cref="Delete(ReadOnlySpan{byte}, WriteOptions?)"/>
    public void Delete(string key, WriteOptions? options = null)
    {
        using var utf8 = PooledUtf8.Encode(key);
        Delete(utf8.First, options);
    }

    /// <summary>Applies a merge operation to a key.</summary>
    public unsafe void Merge(ReadOnlySpan<byte> key, ReadOnlySpan<byte> value, WriteOptions? options = null)
    {
        nint err = default;
        fixed (byte* k = key)
        fixed (byte* v = value)
            NativeMethods.rocksdb_transactiondb_merge(Handle, (options ?? _defaultWriteOptions).Handle,
                k, (nuint)key.Length, v, (nuint)value.Length, ref err);
        GC.KeepAlive(options);
        NativeMethods.ThrowOnError(err);
    }

    /// <inheritdoc cref="Merge(ReadOnlySpan{byte}, ReadOnlySpan{byte}, WriteOptions?)"/>
    public unsafe void Merge(ReadOnlySpan<byte> key, ReadOnlySpan<byte> value, ColumnFamilyHandle cf, WriteOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(cf);

        nint err = default;
        fixed (byte* k = key)
        fixed (byte* v = value)
            NativeMethods.rocksdb_transactiondb_merge_cf(Handle, (options ?? _defaultWriteOptions).Handle, cf.Handle,
                k, (nuint)key.Length, v, (nuint)value.Length, ref err);
        GC.KeepAlive(options);
        NativeMethods.ThrowOnError(err);
    }

    /// <summary>Applies a write batch atomically.</summary>
    public void Write(WriteBatch batch, WriteOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(batch);

        nint err = default;
        NativeMethods.rocksdb_transactiondb_write(Handle, (options ?? _defaultWriteOptions).Handle, batch.Handle, ref err);
        GC.KeepAlive(options);
        GC.KeepAlive(batch);
        NativeMethods.ThrowOnError(err);
    }

    /// <summary>Reads a key, or returns <see langword="null"/> if it is absent.</summary>
    public byte[]? Get(ReadOnlySpan<byte> key, ReadOptions? options = null)
        => NativeMethods.CopyPinnedAndDestroy(GetPinnedHandle(key, options));

    /// <inheritdoc cref="Get(ReadOnlySpan{byte}, ReadOptions?)"/>
    public byte[]? Get(ReadOnlySpan<byte> key, ColumnFamilyHandle cf, ReadOptions? options = null)
        => NativeMethods.CopyPinnedAndDestroy(GetPinnedHandle(key, cf, options));

    /// <summary>
    /// Reads several keys from the default column family in one call, outside
    /// any transaction.
    /// </summary>
    /// <returns>One entry per key, <see langword="null"/> where the key is absent.</returns>
    /// <remarks>
    /// Sees committed data only, and takes no locks. Use
    /// <see cref="Transaction.MultiGet(IReadOnlyList{byte[]}, ReadOptions?)"/> to
    /// see a transaction's own writes, or <see cref="Transaction.MultiGetForUpdate(IReadOnlyList{byte[]}, ReadOptions?)"/>
    /// to lock what was read.
    /// </remarks>
    public byte[]?[] MultiGet(IReadOnlyList<byte[]> keys, ReadOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(keys);
        return MultiGetSingleFamily(keys, GetDefaultColumnFamily(), options);
    }

    /// <summary>Reads several keys from <paramref name="cf"/> in one call.</summary>
    /// <inheritdoc cref="MultiGet(IReadOnlyList{byte[]}, ReadOptions?)" path="/returns"/>
    /// <inheritdoc cref="MultiGet(IReadOnlyList{byte[]}, ReadOptions?)" path="/remarks"/>
    public byte[]?[] MultiGet(IReadOnlyList<byte[]> keys, ColumnFamilyHandle cf, ReadOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(keys);
        ArgumentNullException.ThrowIfNull(cf);
        return MultiGetSingleFamily(keys, cf, options);
    }

    /// <summary>
    /// Reads several keys from <paramref name="cf"/> in one call, outside any
    /// transaction, without copying the values into managed memory.
    /// </summary>
    /// <param name="keys">The keys to read.</param>
    /// <param name="cf">The column family to read from.</param>
    /// <param name="sortedInput">
    /// Set this when <paramref name="keys"/> is already in the database's sort
    /// order, which lets RocksDb skip sorting them. Passing
    /// <see langword="true"/> for unsorted keys gives wrong results, so leave it
    /// alone unless the order is guaranteed.
    /// </param>
    /// <param name="options">Read options, or <see langword="null"/> for the defaults.</param>
    /// <returns>
    /// One entry per key, <see langword="null"/> where the key was absent. Every
    /// non-null entry must be disposed; see <see cref="PinnableSlice"/>.
    /// </returns>
    /// <remarks>
    /// The batched counterpart to
    /// <see cref="GetPinned(ReadOnlySpan{byte}, ColumnFamilyHandle, ReadOptions?)"/>,
    /// and like <see cref="MultiGet(IReadOnlyList{byte[]}, ReadOptions?)"/> it
    /// sees committed data only and takes no locks. RocksDb offers this only per
    /// column family, so there is no cross-family or default-family overload.
    /// </remarks>
    public unsafe PinnableSlice?[] MultiGetPinned(
        IReadOnlyList<byte[]> keys, ColumnFamilyHandle cf, bool sortedInput = false, ReadOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(keys);
        ArgumentNullException.ThrowIfNull(cf);

        int n = keys.Count;
        if (n == 0)
        {
            return [];
        }

        using var batch = new NativeKeyBatch(keys);
        BatchedMultiGet(batch, cf, sortedInput, options);

        // Wrap everything before throwing, so a failure in one key does not leak
        // the slices RocksDb allocated for the others.
        var results = new PinnableSlice?[n];
        for (int i = 0; i < n; i++)
        {
            if (batch.Values[i] != nint.Zero)
            {
                results[i] = new PinnableSlice(batch.Values[i], this);
            }
        }

        try
        {
            NativeMethods.ThrowFirstError(batch.Errors, n);
        }
        catch
        {
            foreach (PinnableSlice? slice in results)
            {
                slice?.Dispose();
            }

            throw;
        }

        return results;
    }

    /// <summary>
    /// Reads keys that all come from one column family through RocksDb's
    /// batched read (RocksDb 11.14), which sorts the keys and reads blocks in
    /// batches, and leaves one copy per value rather than the three
    /// <c>rocksdb_transactiondb_multi_get</c> makes.
    /// </summary>
    private byte[]?[] MultiGetSingleFamily(IReadOnlyList<byte[]> keys, ColumnFamilyHandle cf, ReadOptions? options)
    {
        if (keys.Count == 0)
        {
            return [];
        }

        using var batch = new NativeKeyBatch(keys);
        BatchedMultiGet(batch, cf, sortedInput: false, options);
        return NativeMethods.CopyAndDestroyPinnedBatch(batch);
    }

    /// <summary>
    /// Runs <c>rocksdb_transactiondb_batched_multi_get_cf</c> over
    /// <paramref name="batch"/>, leaving a pinned slice or zero in each value
    /// slot.
    /// </summary>
    private unsafe void BatchedMultiGet(in NativeKeyBatch batch, ColumnFamilyHandle cf, bool sortedInput, ReadOptions? options)
    {
        NativeMethods.rocksdb_transactiondb_batched_multi_get_cf(Handle, (options ?? _defaultReadOptions).Handle,
            cf.Handle, (nuint)batch.Count, batch.Keys, batch.KeySizes, batch.Values, (byte**)batch.Errors,
            sortedInput ? (byte)1 : (byte)0);
        GC.KeepAlive(options);
        GC.KeepAlive(cf);
    }

    /// <summary>
    /// Reads several keys in one call, each from the column family at the same
    /// position in <paramref name="columnFamilies"/>.
    /// </summary>
    /// <inheritdoc cref="MultiGet(IReadOnlyList{byte[]}, ReadOptions?)" path="/returns"/>
    /// <exception cref="ArgumentException">The two lists are of different lengths.</exception>
    public byte[]?[] MultiGet(
        IReadOnlyList<byte[]> keys, IReadOnlyList<ColumnFamilyHandle> columnFamilies, ReadOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(keys);
        ArgumentNullException.ThrowIfNull(columnFamilies);

        if (keys.Count != columnFamilies.Count)
        {
            throw new ArgumentException(
                $"One column family per key is required: {keys.Count} keys, {columnFamilies.Count} families.",
                nameof(columnFamilies));
        }

        nint[] handles = new nint[columnFamilies.Count];
        for (int i = 0; i < handles.Length; i++)
        {
            ColumnFamilyHandle cf = columnFamilies[i]
                ?? throw new ArgumentException("Column family handles cannot be null.", nameof(columnFamilies));
            handles[i] = cf.Handle;
        }

        return MultiGetCore(keys, handles, options);
    }

    /// <summary>
    /// Reads keys that each name their own column family, one handle per key in
    /// <paramref name="columnFamilies"/>.
    /// </summary>
    private unsafe byte[]?[] MultiGetCore(IReadOnlyList<byte[]> keys, nint[] columnFamilies, ReadOptions? options)
    {
        ArgumentNullException.ThrowIfNull(keys);

        int n = keys.Count;
        if (n == 0)
        {
            return [];
        }

        using var batch = new NativeKeyBatch(keys);
        nint opts = (options ?? _defaultReadOptions).Handle;

        fixed (nint* cfp = columnFamilies)
            NativeMethods.rocksdb_transactiondb_multi_get_cf(
                Handle, opts, cfp, (nuint)n, batch.Keys, batch.KeySizes,
                (byte**)batch.Values, batch.ValueSizes, (byte**)batch.Errors);

        GC.KeepAlive(options);
        return NativeMethods.CopyAndFreeBatch(batch);
    }

    /// <summary>Reads a UTF-8 key as a string, or <see langword="null"/> if absent.</summary>
    public string? GetString(string key, ReadOptions? options = null)
    {
        using var utf8 = PooledUtf8.Encode(key);
        return NativeMethods.DecodePinnedAndDestroy(GetPinnedHandle(utf8.First, options));
    }

    /// <inheritdoc cref="GetString(string, ReadOptions?)"/>
    public string? GetString(string key, ColumnFamilyHandle cf, ReadOptions? options = null)
    {
        using var utf8 = PooledUtf8.Encode(key);
        return NativeMethods.DecodePinnedAndDestroy(GetPinnedHandle(utf8.First, cf, options));
    }

    /// <summary>
    /// Reads a key without copying the value into managed memory, or returns
    /// <see langword="null"/> if it is absent.
    /// </summary>
    public PinnableSlice? GetPinned(ReadOnlySpan<byte> key, ReadOptions? options = null)
    {
        nint slice = GetPinnedHandle(key, options);
        return slice == nint.Zero ? null : new PinnableSlice(slice, this);
    }

    /// <inheritdoc cref="GetPinned(ReadOnlySpan{byte}, ReadOptions?)"/>
    public PinnableSlice? GetPinned(ReadOnlySpan<byte> key, ColumnFamilyHandle cf, ReadOptions? options = null)
    {
        nint slice = GetPinnedHandle(key, cf, options);
        return slice == nint.Zero ? null : new PinnableSlice(slice, this);
    }

    // The native pinned reads, which the copying reads go through too, rather
    // than through rocksdb_transactiondb_get, which is a pinned read underneath
    // that then copies the value twice; see NativeMethods.CopyPinnedAndDestroy.
    // Each returns zero when the key is absent, and the caller owns the slice.

    private unsafe nint GetPinnedHandle(ReadOnlySpan<byte> key, ReadOptions? options)
    {
        nint err = default;
        nint slice;
        fixed (byte* k = key)
            slice = NativeMethods.rocksdb_transactiondb_get_pinned(Handle, (options ?? _defaultReadOptions).Handle,
                k, (nuint)key.Length, ref err);
        GC.KeepAlive(options);

        NativeMethods.ThrowOnError(err);
        return slice;
    }

    private unsafe nint GetPinnedHandle(ReadOnlySpan<byte> key, ColumnFamilyHandle cf, ReadOptions? options)
    {
        ArgumentNullException.ThrowIfNull(cf);

        nint err = default;
        nint slice;
        fixed (byte* k = key)
            slice = NativeMethods.rocksdb_transactiondb_get_pinned_cf(Handle, (options ?? _defaultReadOptions).Handle,
                cf.Handle, k, (nuint)key.Length, ref err);
        GC.KeepAlive(options);

        NativeMethods.ThrowOnError(err);
        return slice;
    }

    // ── Exact existence, and reads decoded in place ──────────────────────────

    /// <summary>
    /// Returns whether <paramref name="key"/> exists, exactly, without copying
    /// its value.
    /// </summary>
    /// <remarks>
    /// Unlike <c>KeyMayExist</c>, which consults only the bloom filters and can
    /// answer yes for a key that is absent, this is a real read and is never
    /// wrong. It costs the same as reading the value, less the copy: the value
    /// is located and pinned, then released unread.
    /// </remarks>
    /// <exception cref="RocksDbException">The read failed, as opposed to finding nothing.</exception>
    public bool ContainsKey(ReadOnlySpan<byte> key, ReadOptions? options = null)
        => NativeMethods.DestroyPinned(GetPinnedHandle(key, options));

    /// <inheritdoc cref="ContainsKey(ReadOnlySpan{byte}, ReadOptions?)"/>
    public bool ContainsKey(ReadOnlySpan<byte> key, ColumnFamilyHandle cf, ReadOptions? options = null)
        => NativeMethods.DestroyPinned(GetPinnedHandle(key, cf, options));

    /// <summary>Returns whether the UTF-8 encoded <paramref name="key"/> exists, exactly.</summary>
    /// <inheritdoc cref="ContainsKey(ReadOnlySpan{byte}, ReadOptions?)" path="/remarks"/>
    public bool ContainsKey(string key, ReadOptions? options = null)
    {
        using var utf8 = PooledUtf8.Encode(key);
        return ContainsKey(utf8.First, options);
    }

    /// <summary>Returns whether the UTF-8 encoded <paramref name="key"/> exists in <paramref name="cf"/>, exactly.</summary>
    /// <inheritdoc cref="ContainsKey(ReadOnlySpan{byte}, ReadOptions?)" path="/remarks"/>
    public bool ContainsKey(string key, ColumnFamilyHandle cf, ReadOptions? options = null)
    {
        using var utf8 = PooledUtf8.Encode(key);
        return ContainsKey(utf8.First, cf, options);
    }

    /// <summary>
    /// Reads <paramref name="key"/> and decodes its value in place, without
    /// copying it into a managed array.
    /// </summary>
    /// <typeparam name="T">What the value decodes to.</typeparam>
    /// <param name="key">The key to read.</param>
    /// <param name="decode">
    /// Turns the value into a <typeparamref name="T"/>. The span it is given is
    /// valid only until it returns. Not called when the key is absent.
    /// </param>
    /// <param name="value">The decoded value, when the key was found.</param>
    /// <param name="options">Read options, or <see langword="null"/> for the defaults.</param>
    /// <returns><see langword="true"/> if the key was found.</returns>
    /// <remarks>
    /// <para>
    /// The value is read through a pinned slice and released once
    /// <paramref name="decode"/> returns, or throws; an exception from the
    /// decoder reaches the caller unchanged. Compared with decoding the array
    /// <c>Get</c> returns, this saves allocating and copying the value.
    /// </para>
    /// <para>
    /// A <c>static</c> lambda allocates nothing. A decoder that needs state,
    /// such as serializer options, can take it through the overload with a
    /// state argument instead of capturing it.
    /// </para>
    /// </remarks>
    /// <exception cref="RocksDbException">The read failed, as opposed to finding nothing.</exception>
    public bool TryGet<T>(ReadOnlySpan<byte> key, ValueDecoder<T> decode, [MaybeNullWhen(false)] out T value,
        ReadOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(decode);
        return NativeMethods.DecodePinnedAndDestroy(GetPinnedHandle(key, options), decode, out value);
    }

    /// <inheritdoc cref="TryGet{T}(ReadOnlySpan{byte}, ValueDecoder{T}, out T, ReadOptions?)"/>
    public bool TryGet<T>(ReadOnlySpan<byte> key, ColumnFamilyHandle cf, ValueDecoder<T> decode,
        [MaybeNullWhen(false)] out T value, ReadOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(decode);
        return NativeMethods.DecodePinnedAndDestroy(GetPinnedHandle(key, cf, options), decode, out value);
    }

    /// <summary>
    /// Reads <paramref name="key"/> and decodes its value in place, passing
    /// <paramref name="state"/> to the decoder rather than having it captured.
    /// </summary>
    /// <typeparam name="TState">The state the decoder needs.</typeparam>
    /// <typeparam name="T">What the value decodes to.</typeparam>
    /// <param name="key">The key to read.</param>
    /// <param name="state">Passed to <paramref name="decode"/> unchanged.</param>
    /// <param name="decode">
    /// Turns the value into a <typeparamref name="T"/>. The span it is given is
    /// valid only until it returns. Not called when the key is absent.
    /// </param>
    /// <param name="value">The decoded value, when the key was found.</param>
    /// <param name="options">Read options, or <see langword="null"/> for the defaults.</param>
    /// <returns><see langword="true"/> if the key was found.</returns>
    /// <inheritdoc cref="TryGet{T}(ReadOnlySpan{byte}, ValueDecoder{T}, out T, ReadOptions?)" path="/remarks"/>
    /// <exception cref="RocksDbException">The read failed, as opposed to finding nothing.</exception>
    public bool TryGet<TState, T>(ReadOnlySpan<byte> key, TState state, ValueDecoder<TState, T> decode,
        [MaybeNullWhen(false)] out T value, ReadOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(decode);
        return NativeMethods.DecodePinnedAndDestroy(GetPinnedHandle(key, options), state, decode, out value);
    }

    /// <inheritdoc cref="TryGet{TState, T}(ReadOnlySpan{byte}, TState, ValueDecoder{TState, T}, out T, ReadOptions?)"/>
    public bool TryGet<TState, T>(ReadOnlySpan<byte> key, ColumnFamilyHandle cf, TState state,
        ValueDecoder<TState, T> decode, [MaybeNullWhen(false)] out T value, ReadOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(decode);
        return NativeMethods.DecodePinnedAndDestroy(GetPinnedHandle(key, cf, options), state, decode, out value);
    }

    // ── Iterators and snapshots ──────────────────────────────────────────────

    /// <summary>Creates an iterator over the default column family.</summary>
    public Iterator NewIterator(ReadOptions? options = null)
    {
        nint handle = NativeMethods.rocksdb_transactiondb_create_iterator(
            Handle, (options ?? _defaultReadOptions).Handle);

        return Iterator.FromHandle(handle, this, options);
    }

    /// <inheritdoc cref="NewIterator(ReadOptions?)"/>
    public Iterator NewIterator(ColumnFamilyHandle cf, ReadOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(cf);

        nint handle = NativeMethods.rocksdb_transactiondb_create_iterator_cf(
            Handle, (options ?? _defaultReadOptions).Handle, cf.Handle);

        return Iterator.FromHandle(handle, this, options);
    }

    /// <summary>Takes a point-in-time snapshot.</summary>
    public Snapshot NewSnapshot()
        => new(NativeMethods.rocksdb_transactiondb_create_snapshot(Handle), this);

    // ── Column families ──────────────────────────────────────────────────────

    /// <summary>Creates a column family and returns its handle.</summary>
    public ColumnFamilyHandle CreateColumnFamily(DbOptions options, string name)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrEmpty(name);

        nint err = default;
        nint handle = NativeMethods.rocksdb_transactiondb_create_column_family(Handle, options.Handle, name, ref err);
        NativeMethods.ThrowOnError(err);

        _columnFamilyOptions.Add(options);

        var cf = new ColumnFamilyHandle(handle);
        cf.SetParent(this);
        _columnFamilies.Add(name, cf);
        return cf;
    }

    /// <summary>Returns the handle for the column family called <paramref name="name"/>.</summary>
    /// <exception cref="KeyNotFoundException">No such column family is known.</exception>
    public ColumnFamilyHandle GetColumnFamily(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);

        return TryGetColumnFamily(name, out ColumnFamilyHandle? cf)
            ? cf
            : throw new KeyNotFoundException(
                $"No column family named '{name}' is known to this database. " +
                $"Known families: {string.Join(", ", ColumnFamilyNames)}.");
    }

    /// <summary>
    /// Looks up a column family handle, returning false rather than throwing
    /// when there is none.
    /// </summary>
    /// <inheritdoc cref="RocksDb.TryGetColumnFamily" path="/exception"/>
    public bool TryGetColumnFamily(string name, [NotNullWhen(true)] out ColumnFamilyHandle? columnFamily)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);

        // Every database has a default family, even one opened without naming
        // any, so the registry resolves it on demand rather than reporting it
        // as unknown. Without that the listing and the lookup disagreed:
        // ColumnFamilyNames reported "default" and asking for it threw, with a
        // message that listed it among the known families.
        return _columnFamilies.TryGet(name, CreateDefaultColumnFamily, out columnFamily);
    }

    /// <summary>
    /// Returns a non-owning wrapper around the default column family handle.
    /// Do <em>not</em> call Dispose on the returned handle — its lifetime is
    /// managed by the database.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The handle is only reachable through the underlying non-transactional
    /// database, since <c>rocksdb_get_default_column_family_handle</c> takes a
    /// <c>rocksdb_t*</c>. <c>rocksdb_transactiondb_get_base_db</c> allocates a
    /// <c>rocksdb_t</c> wrapper around a <c>DB*</c> this database owns, and
    /// <c>rocksdb_transactiondb_close_base_db</c> deletes that wrapper and
    /// nothing else — so the base database is not closed, and the column family
    /// handle taken from it outlives the wrapper it came through.
    /// </para>
    /// <para>
    /// Cached, because each call allocates a fresh
    /// <c>rocksdb_column_family_handle_t</c> and the wrapper is non-owning, so
    /// every call would otherwise leak one.
    /// </para>
    /// </remarks>
    public ColumnFamilyHandle GetDefaultColumnFamily()
        => _columnFamilies.GetDefault(CreateDefaultColumnFamily);

    private ColumnFamilyHandle CreateDefaultColumnFamily()
    {
        nint baseDb = NativeMethods.rocksdb_transactiondb_get_base_db(Handle);
        nint h;
        try
        {
            h = NativeMethods.rocksdb_get_default_column_family_handle(baseDb);
        }
        finally
        {
            // Releases only the rocksdb_t wrapper allocated above. Using
            // rocksdb_close here instead would shut the real database.
            NativeMethods.rocksdb_transactiondb_close_base_db(baseDb);
        }

        var cf = new ColumnFamilyHandle(h);

        // Destroyed like any other handle rather than transferred away: the
        // native call sets immortal on the struct it allocates, and
        // rocksdb_column_family_handle_destroy honours that by deleting only
        // the wrapper and leaving the column family alone.
        cf.SetParent(this);
        return cf;
    }

    /// <inheritdoc cref="RocksDb.ColumnFamilyNames"/>
    public IReadOnlyCollection<string> ColumnFamilyNames => _columnFamilies.Names;

    // ── Maintenance ──────────────────────────────────────────────────────────

    /// <summary>Flushes the memtable to disk.</summary>
    public void Flush(FlushOptions? options = null)
    {
        nint err = default;
        NativeMethods.rocksdb_transactiondb_flush(Handle, (options ?? _defaultFlushOptions).Handle, ref err);
        GC.KeepAlive(options);
        NativeMethods.ThrowOnError(err);
    }

    /// <inheritdoc cref="Flush(FlushOptions?)"/>
    public void Flush(ColumnFamilyHandle cf, FlushOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(cf);

        nint err = default;
        NativeMethods.rocksdb_transactiondb_flush_cf(Handle, (options ?? _defaultFlushOptions).Handle, cf.Handle, ref err);
        GC.KeepAlive(options);
        NativeMethods.ThrowOnError(err);
    }

    /// <summary>Flushes the specified column families together.</summary>
    /// <remarks>
    /// As with <see cref="RocksDb.Flush(IReadOnlyList{ColumnFamilyHandle}, FlushOptions?)"/>,
    /// an empty list flushes nothing.
    /// </remarks>
    public unsafe void Flush(IReadOnlyList<ColumnFamilyHandle> columnFamilies, FlushOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(columnFamilies);

        if (columnFamilies.Count == 0)
        {
            return;
        }

        nint[] handles = new nint[columnFamilies.Count];
        for (int i = 0; i < handles.Length; i++)
        {
            ColumnFamilyHandle cf = columnFamilies[i]
                ?? throw new ArgumentException("Column family handles cannot be null.", nameof(columnFamilies));
            handles[i] = cf.Handle;
        }

        nint err = default;
        fixed (nint* ptr = handles)
            NativeMethods.rocksdb_transactiondb_flush_cfs(
                Handle, (options ?? _defaultFlushOptions).Handle, ptr, handles.Length, ref err);
        GC.KeepAlive(options);
        NativeMethods.ThrowOnError(err);
    }

    /// <summary>Creates a checkpoint object for this database.</summary>
    /// <remarks>
    /// The same on-disk snapshot <see cref="Checkpoint.Create(RocksDb)"/> takes
    /// of an ordinary database. Committed transactions are in it; one still in
    /// progress is not, since nothing it wrote is in the database until it
    /// commits. Dispose the checkpoint before this database: it registers as a
    /// child, so the ordering is enforced rather than merely documented.
    /// </remarks>
    public Checkpoint CreateCheckpoint()
    {
        nint err = default;
        nint handle = NativeMethods.rocksdb_transactiondb_checkpoint_object_create(Handle, ref err);
        NativeMethods.ThrowOnError(err);

        return Checkpoint.FromHandle(handle, this);
    }

    /// <summary>Flushes the write-ahead log.</summary>
    /// <param name="sync">
    /// Whether to fsync the file as well. Flushing without syncing hands the
    /// buffer to the operating system and nothing more.
    /// </param>
    /// <remarks>
    /// There is no default, and there used to be one that disagreed with
    /// <see cref="RocksDb.FlushWal(bool)"/>. See that method for why both now
    /// require the argument.
    /// </remarks>
    public void FlushWal(bool sync)
    {
        nint err = default;
        NativeMethods.rocksdb_transactiondb_flush_wal(Handle, sync ? (byte)1 : (byte)0, ref err);
        NativeMethods.ThrowOnError(err);
    }

    /// <summary>
    /// Flushes the write-ahead log, with control over the rate limiter priority
    /// as well as syncing.
    /// </summary>
    /// <remarks>
    /// The counterpart to <see cref="RocksDb.FlushWal(FlushWalOptions)"/>, which
    /// this type was missing even though the C API has it.
    /// </remarks>
    public void FlushWal(FlushWalOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        nint err = default;
        NativeMethods.rocksdb_transactiondb_flush_wal_with_options(Handle, options.Handle, ref err);
        GC.KeepAlive(options);
        NativeMethods.ThrowOnError(err);
    }

    /// <summary>Reads a string-valued RocksDb property.</summary>
    public string? GetProperty(string propertyName)
    {
        ArgumentException.ThrowIfNullOrEmpty(propertyName);

        nint ptr = NativeMethods.rocksdb_transactiondb_property_value(Handle, propertyName);
        if (ptr == nint.Zero)
        {
            return null;
        }

        string? value = Marshal.PtrToStringUTF8(ptr);
        NativeMethods.rocksdb_free(ptr);
        return value;
    }

    /// <summary>Reads an integer-valued RocksDb property.</summary>
    public unsafe ulong? GetPropertyInt(string propertyName)
    {
        ArgumentException.ThrowIfNullOrEmpty(propertyName);

        ulong value;
        int found = NativeMethods.rocksdb_transactiondb_property_int(Handle, propertyName, &value);
        return found == 0 ? value : null;
    }

    protected override void DisposeHandle()
    {
        NativeMethods.rocksdb_transactiondb_close(Handle);
    }

    protected override void DisposeUnmanagedResources()
    {
        // Column family handles and transactions must go before the database
        // closes, for the same reason as on RocksDb: their destructors reach
        // into database internals. Each registered this as its parent, so the
        // base releases them, newest first, before closing.
        base.DisposeUnmanagedResources();

        // After the close, so that callbacks the options own outlive the
        // database that calls them. Releasing the hold taken at Open rather
        // than disposing outright, so a caller who disposed the options early
        // defers to this instead of destroying a comparator under a live
        // database.
        _ownedOptions.ReleaseHolder();

        // Likewise every column family's options, for the same reason.
        _columnFamilyOptions.Release();
    }
}

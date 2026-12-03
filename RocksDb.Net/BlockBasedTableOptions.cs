using System.Runtime.InteropServices;
using System.Text;

namespace RocksDbNet;

/// <summary>Index type for block-based table.</summary>
public enum BlockBasedTableIndexType
{
    /// <summary>
    /// One sorted index searched by bisection. The default, and the right
    /// answer unless the index has grown large enough to be a problem.
    /// </summary>
    BinarySearch = 0,

    /// <summary>
    /// A hash index keyed on the key prefix, which turns a prefix lookup into
    /// a direct hit rather than a search. Needs a prefix extractor to be
    /// configured and costs extra space.
    /// </summary>
    HashSearch = 1,

    /// <summary>
    /// A partitioned index: a small top-level index locates the index
    /// partition, which is then searched.
    /// </summary>
    /// <remarks>
    /// The point is that only the top level and the one partition needed have
    /// to be resident, so a large index no longer has to be loaded whole.
    /// Worth it for big files; unnecessary overhead for small ones.
    /// </remarks>
    TwoLevelIndexSearch = 2,
}

/// <summary>Checksum algorithm used to protect each block.</summary>
/// <remarks>
/// <para>
/// Mirrors <c>ChecksumType</c> in <c>include/rocksdb/table.h</c> at the pinned
/// version. The numbering is doubly safe to rely on: the value is written into
/// every SST file and read back by whichever version opens it later, so it
/// cannot be renumbered without breaking every file already on disk.
/// </para>
/// <para>
/// Checked against the running library as well as the header. The C API
/// accepts exactly 0 to 4 and rejects anything outside, naming
/// <c>ChecksumType</c> when it does; a fresh
/// <see cref="BlockBasedTableOptions"/> reports 4; and RocksDb's own option
/// parser accepts exactly the five names these members are called after.
/// </para>
/// <para>
/// Selecting one by name also works without this enum, through
/// <c>DbOptions.WithOptionsFromString("block_based_table_factory={checksum=kXXH3;}")</c>.
/// </para>
/// </remarks>
public enum ChecksumType
{
    /// <summary>
    /// No checksum. Corruption in a block is not detected, so this trades the
    /// only mechanism that notices a damaged file for a little write time.
    /// </summary>
    None = 0,

    /// <summary>CRC32C, hardware-accelerated on most processors.</summary>
    Crc32c = 1,

    /// <summary>xxHash, 32-bit output.</summary>
    XxHash = 2,

    /// <summary>xxHash64, truncated to 32 bits in the block trailer.</summary>
    XxHash64 = 3,

    /// <summary>
    /// XXH3, the default. Faster than the rest on current processors.
    /// </summary>
    Xxh3 = 4,
}

/// <summary>
/// Index type used inside a data block, which controls how a key is located
/// once its block has been read.
/// </summary>
public enum DataBlockIndexType
{
    /// <summary>Binary search over the block's restart points.</summary>
    BinarySearch = 0,

    /// <summary>
    /// Binary search plus a hash table, which makes point lookups faster at the
    /// cost of some space. See
    /// <see cref="BlockBasedTableOptions.DataBlockHashTableUtilRatio"/>.
    /// </summary>
    BinarySearchAndHash = 1,
}

/// <summary>Search algorithm used within an index block.</summary>
public enum IndexBlockSearchType
{
    /// <summary>Binary search.</summary>
    Binary = 0,

    /// <summary>Interpolation search, which can beat binary search on uniform keys.</summary>
    Interpolation = 1,

    /// <summary>Let RocksDb choose.</summary>
    Auto = 2,
}

/// <summary>
/// How much of the index key RocksDb may discard to save space.
/// </summary>
/// <remarks>
/// Mirrored from <c>BlockBasedTableOptions::IndexShorteningMode</c> in
/// <c>include/rocksdb/table.h</c> because the C API declares this parameter as a
/// plain <c>int</c>.
/// </remarks>
public enum IndexShortening
{
    /// <summary>Store full keys in the index.</summary>
    NoShortening = 0,

    /// <summary>
    /// Shorten the separator keys between blocks, but keep the last index key
    /// whole since it bounds the file.
    /// </summary>
    ShortenSeparators = 1,

    /// <summary>Shorten both the separators and the key after the last block.</summary>
    ShortenSeparatorsAndSuccessor = 2,
}

/// <summary>
/// How a user-defined (custom) index relates to the standard index selected
/// by <see cref="BlockBasedTableOptions.IndexType"/>: which are built, and
/// which one reads use by default. Experimental.
/// </summary>
/// <remarks>
/// <para>
/// Mirrored from <c>BlockBasedTableOptions::IndexMode</c> in
/// <c>include/rocksdb/table.h</c> because the C API declares this parameter as a
/// plain <c>int</c>. The numbers are not in migration order:
/// <see cref="StandardRequired"/> was added last and kept the older values
/// stable.
/// </para>
/// <para>
/// RocksDb's recommended migration path, each step producing files the next
/// can read, is <see cref="StandardDefault"/>, <see cref="StandardRequired"/>,
/// <see cref="CustomDefault"/>, <see cref="CustomOnly"/>.
/// <see cref="CustomDefault"/> and <see cref="CustomOnly"/> need a factory set
/// with <see cref="BlockBasedTableOptions.SetUserDefinedIndexFactoryFromString"/>,
/// and do not work with a partitioned index or partitioned filters.
/// </para>
/// </remarks>
public enum BlockBasedTableIndexMode
{
    /// <summary>
    /// Only the standard index is built and used; a configured factory is
    /// ignored.
    /// </summary>
    StandardOnly = 0,

    /// <summary>
    /// Both indexes are built and reads use the standard one. A file without
    /// the custom index opens with a warning. The default, and identical to
    /// <see cref="StandardOnly"/> when no factory is configured.
    /// </summary>
    StandardDefault = 1,

    /// <summary>
    /// Both indexes are built and every read, including compaction and checksum
    /// verification, goes through the custom one. The standard index stays
    /// as a fallback for rollback.
    /// </summary>
    CustomDefault = 2,

    /// <summary>
    /// Only the custom index is built; the standard index is a stub. Needs
    /// <see cref="BlockBasedTableOptions.FormatVersion"/> 6 or later, and
    /// rolling back means compacting under <see cref="CustomDefault"/> first.
    /// </summary>
    CustomOnly = 3,

    /// <summary>
    /// Reads as <see cref="StandardDefault"/> does, but opening a file that
    /// lacks the custom index fails when a factory is configured.
    /// </summary>
    StandardRequired = 4,
}

/// <summary>
/// Whether newly written blocks are inserted into the block cache before anyone
/// reads them.
/// </summary>
/// <remarks>
/// Mirrored from <c>BlockBasedTableOptions::PrepopulateBlockCache</c> in
/// <c>include/rocksdb/table.h</c> because the C API declares this parameter as a
/// plain <c>int</c>.
/// </remarks>
public enum PrepopulateBlockCache
{
    /// <summary>Do not prepopulate.</summary>
    Disable = 0,

    /// <summary>Prepopulate blocks written by a flush.</summary>
    FlushOnly = 1,

    /// <summary>
    /// Prepopulate blocks written by both flush and compaction. Flush-warmed
    /// blocks enter at low priority and compaction-warmed blocks at bottom
    /// priority.
    /// </summary>
    FlushAndCompaction = 2,
}

/// <summary>
/// When a block stores the user-key prefix all its keys share once, instead of
/// at every restart point. Needs <see cref="BlockBasedTableOptions.FormatVersion"/>
/// 8 or later.
/// </summary>
/// <remarks>
/// Mirrored from <c>BlockBasedTableOptions::OptimizeKeyCommonPrefix</c> in
/// <c>include/rocksdb/table.h</c> because the C API declares this parameter as a
/// plain <c>int</c>.
/// </remarks>
public enum OptimizeKeyCommonPrefix
{
    /// <summary>Never.</summary>
    Disabled = 0,

    /// <summary>
    /// Only where it also speeds up <c>Seek</c>, which is with the built-in
    /// bytewise or reverse-bytewise comparator. The default.
    /// </summary>
    IfFastSeek = 1,

    /// <summary>
    /// With every comparator. Custom comparators get the smaller blocks but not
    /// the faster seek, and pay a little read CPU to rebuild full keys.
    /// </summary>
    Enabled = 2,
}

/// <summary>
/// Options for the block-based table format.
/// Configure and then pass to <see cref="DbOptions.BlockBasedTableFactory"/>.
/// Maps to <c>rocksdb_block_based_table_options_t</c>.
/// </summary>
public sealed class BlockBasedTableOptions : RocksDbHandle
{
    public BlockBasedTableOptions()
        : base(NativeMethods.rocksdb_block_based_options_create())
    {
    }

    /// <summary>Sets the block cache to use for this table.</summary>
    /// <remarks>
    /// Passing <see langword="null"/> does nothing at all; it does not disable
    /// caching and it does not clear a cache set earlier, because the C API
    /// ignores a null argument here. To run without a block cache, leave this
    /// unset, or set <see cref="NoBlockCache"/>.
    /// </remarks>
    public BlockBasedTableOptions SetBlockCache(Cache? cache)
    {
        NativeMethods.rocksdb_block_based_options_set_block_cache(Handle, cache?.Handle ?? nint.Zero);
        return this;
    }

    /// <summary>Disables the block cache entirely.</summary>
    public bool NoBlockCache
    {
        get => NativeMethods.rocksdb_block_based_options_get_no_block_cache(Handle) != 0;
        set => NativeMethods.rocksdb_block_based_options_set_no_block_cache(Handle, value ? (byte)1 : (byte)0);
    }

    /// <summary>Block size (in bytes). Defaults to 4 KB.</summary>
    public ulong BlockSize
    {
        get => (ulong)NativeMethods.rocksdb_block_based_options_get_block_size(Handle);
        set => NativeMethods.rocksdb_block_based_options_set_block_size(Handle, (nuint)value);
    }

    /// <summary>Attaches a filter policy (e.g. Bloom filter).</summary>
    public BlockBasedTableOptions SetFilterPolicy(FilterPolicy? policy)
    {
        policy?.AttachExclusively(nameof(SetFilterPolicy));
        NativeMethods.rocksdb_block_based_options_set_filter_policy(Handle, policy?.Handle ?? nint.Zero);
        return this;
    }

    /// <summary>If true, the entire key is used for filtering; otherwise only the prefix.</summary>
    public bool WholeKeyFiltering
    {
        get => NativeMethods.rocksdb_block_based_options_get_whole_key_filtering(Handle) != 0;
        set => NativeMethods.rocksdb_block_based_options_set_whole_key_filtering(Handle, value ? (byte)1 : (byte)0);
    }

    /// <summary>Format version of the SST table. Higher versions offer more features.</summary>
    public int FormatVersion
    {
        // The native getter returns uint while the setter takes int.
        get => checked((int)NativeMethods.rocksdb_block_based_options_get_format_version(Handle));
        set => NativeMethods.rocksdb_block_based_options_set_format_version(Handle, value);
    }

    /// <summary>Type of index used in the block-based table.</summary>
    public BlockBasedTableIndexType IndexType
    {
        get => (BlockBasedTableIndexType)NativeMethods.rocksdb_block_based_options_get_index_type(Handle);
        set => NativeMethods.rocksdb_block_based_options_set_index_type(Handle, (int)value);
    }

    /// <summary>If true, index and filter blocks are stored in the block cache.</summary>
    public bool CacheIndexAndFilterBlocks
    {
        get => NativeMethods.rocksdb_block_based_options_get_cache_index_and_filter_blocks(Handle) != 0;
        set => NativeMethods.rocksdb_block_based_options_set_cache_index_and_filter_blocks(Handle, value ? (byte)1 : (byte)0);
    }

    /// <summary>If true, index and filter blocks are given high priority in the block cache.</summary>
    public bool CacheIndexAndFilterBlocksWithHighPriority
    {
        get => NativeMethods.rocksdb_block_based_options_get_cache_index_and_filter_blocks_with_high_priority(Handle) != 0;
        set => NativeMethods.rocksdb_block_based_options_set_cache_index_and_filter_blocks_with_high_priority(Handle, value ? (byte)1 : (byte)0);
    }

    /// <summary>If true, pin level-0 index and filter blocks in the block cache.</summary>
    public bool PinL0FilterAndIndexBlocksInCache
    {
        get => NativeMethods.rocksdb_block_based_options_get_pin_l0_filter_and_index_blocks_in_cache(Handle) != 0;
        set => NativeMethods.rocksdb_block_based_options_set_pin_l0_filter_and_index_blocks_in_cache(Handle, value ? (byte)1 : (byte)0);
    }

    /// <summary>Block size deviation: block is closed once its size is this % smaller than target. Default: 10.</summary>
    public int BlockSizeDeviation
    {
        get => NativeMethods.rocksdb_block_based_options_get_block_size_deviation(Handle);
        set => NativeMethods.rocksdb_block_based_options_set_block_size_deviation(Handle, value);
    }

    /// <summary>Number of keys between restart points in data blocks.</summary>
    public int BlockRestartInterval
    {
        get => NativeMethods.rocksdb_block_based_options_get_block_restart_interval(Handle);
        set => NativeMethods.rocksdb_block_based_options_set_block_restart_interval(Handle, value);
    }

    /// <summary>If true, use partitioned full filters (requires index type <see cref="BlockBasedTableIndexType.TwoLevelIndexSearch"/>).</summary>
    public bool PartitionFilters
    {
        get => NativeMethods.rocksdb_block_based_options_get_partition_filters(Handle) != 0;
        set => NativeMethods.rocksdb_block_based_options_set_partition_filters(Handle, value ? (byte)1 : (byte)0);
    }

    /// <summary>Target size of metadata blocks in bytes.</summary>
    public ulong MetadataBlockSize
    {
        get => NativeMethods.rocksdb_block_based_options_get_metadata_block_size(Handle);
        set => NativeMethods.rocksdb_block_based_options_set_metadata_block_size(Handle, value);
    }

    /// <summary>If true, delta encoding is used for index values to reduce index size.</summary>
    public bool UseDeltaEncoding
    {
        get => NativeMethods.rocksdb_block_based_options_get_use_delta_encoding(Handle) != 0;
        set => NativeMethods.rocksdb_block_based_options_set_use_delta_encoding(Handle, value ? (byte)1 : (byte)0);
    }

    // ── Layout, checksums and index encoding ─────────────────────────────────

    /// <summary>
    /// If true, data blocks are aligned to the block size, which lets the
    /// filesystem read one block without straddling a page boundary.
    /// </summary>
    public bool BlockAlign
    {
        get => NativeMethods.rocksdb_block_based_options_get_block_align(Handle) != 0;
        set => NativeMethods.rocksdb_block_based_options_set_block_align(Handle, value ? (byte)1 : (byte)0);
    }

    /// <summary>Checksum algorithm used to protect each block.</summary>
    /// <remarks>
    /// Defaults to <see cref="ChecksumType.Xxh3"/>. This was an <c>int</c>, on
    /// the grounds that the C API does not publish the values. It does not, but
    /// the header does, and it rejects everything outside 0 to 4, which is the
    /// range the enum covers.
    /// </remarks>
    /// <exception cref="RocksDbException">
    /// The value is not one RocksDb recognises. It is reported when the
    /// database is opened rather than here, since that is when the table
    /// factory is validated.
    /// </exception>
    public ChecksumType Checksum
    {
        get => (ChecksumType)NativeMethods.rocksdb_block_based_options_get_checksum(Handle);
        set => NativeMethods.rocksdb_block_based_options_set_checksum(Handle, checked((sbyte)value));
    }

    /// <summary>Index type used inside a data block.</summary>
    public DataBlockIndexType DataBlockIndexType
    {
        get => (DataBlockIndexType)NativeMethods.rocksdb_block_based_options_get_data_block_index_type(Handle);
        set => NativeMethods.rocksdb_block_based_options_set_data_block_index_type(Handle, (int)value);
    }

    /// <summary>Number of keys between restart points in index blocks.</summary>
    public int IndexBlockRestartInterval
    {
        get => NativeMethods.rocksdb_block_based_options_get_index_block_restart_interval(Handle);
        set => NativeMethods.rocksdb_block_based_options_set_index_block_restart_interval(Handle, value);
    }

    /// <summary>Search algorithm used within an index block.</summary>
    public IndexBlockSearchType IndexBlockSearchType
    {
        get => (IndexBlockSearchType)NativeMethods.rocksdb_block_based_options_get_index_block_search_type(Handle);
        set => NativeMethods.rocksdb_block_based_options_set_index_block_search_type(Handle, (int)value);
    }

    /// <summary>
    /// If true, filters are built to use memory in block-size units, which cuts
    /// the memory a bloom filter wastes at the cost of a slightly higher false
    /// positive rate.
    /// </summary>
    public bool OptimizeFiltersForMemory
    {
        get => NativeMethods.rocksdb_block_based_options_get_optimize_filters_for_memory(Handle) != 0;
        set => NativeMethods.rocksdb_block_based_options_set_optimize_filters_for_memory(Handle, value ? (byte)1 : (byte)0);
    }

    /// <summary>
    /// If true, the top-level index of a partitioned index and filter is pinned
    /// in memory rather than left to be evicted from the block cache.
    /// </summary>
    /// <remarks>
    /// The C API models this as a flag, not as one of the pinning-tier values,
    /// so it is exposed as a <c>bool</c>.
    /// </remarks>
    public bool PinTopLevelIndexAndFilter
    {
        get => NativeMethods.rocksdb_block_based_options_get_pin_top_level_index_and_filter(Handle) != 0;
        set => NativeMethods.rocksdb_block_based_options_set_pin_top_level_index_and_filter(Handle, value ? (byte)1 : (byte)0);
    }

    /// <summary>
    /// If true, keys and values are stored in separate regions of a data block,
    /// which compresses better for workloads with similar keys.
    /// </summary>
    public bool SeparateKeyValueInDataBlock
    {
        get => NativeMethods.rocksdb_block_based_options_get_separate_key_value_in_data_block(Handle) != 0;
        set => NativeMethods.rocksdb_block_based_options_set_separate_key_value_in_data_block(Handle, value ? (byte)1 : (byte)0);
    }

    // ── Readahead, filters and user-defined indexes ──────────────────────────

    /// <summary>How much of the index key RocksDb may discard to save space.</summary>
    public IndexShortening IndexShortening
    {
        get => (IndexShortening)NativeMethods.rocksdb_block_based_options_get_index_shortening(Handle);
        set => NativeMethods.rocksdb_block_based_options_set_index_shortening(Handle, (int)value);
    }

    /// <summary>Whether newly written blocks are inserted into the block cache eagerly.</summary>
    public PrepopulateBlockCache PrepopulateBlockCache
    {
        get => (PrepopulateBlockCache)NativeMethods.rocksdb_block_based_options_get_prepopulate_block_cache(Handle);
        set => NativeMethods.rocksdb_block_based_options_set_prepopulate_block_cache(Handle, (int)value);
    }

    /// <summary>
    /// When data and index blocks store their keys' common prefix once.
    /// Defaults to <see cref="OptimizeKeyCommonPrefix.IfFastSeek"/>.
    /// </summary>
    /// <remarks>
    /// Shrinks blocks, and their block-cache footprint, for data whose keys
    /// share long prefixes. It applies only at
    /// <see cref="FormatVersion"/> 8 or later, which is not the default, and
    /// only with <see cref="UseDeltaEncoding"/>; otherwise it does nothing. Files
    /// written at format version 8 cannot be read by RocksDb before 11.10.
    /// </remarks>
    public OptimizeKeyCommonPrefix OptimizeKeyCommonPrefix
    {
        get => (OptimizeKeyCommonPrefix)NativeMethods.rocksdb_block_based_options_get_optimize_key_common_prefix(Handle);
        set => NativeMethods.rocksdb_block_based_options_set_optimize_key_common_prefix(Handle, (int)value);
    }

    /// <summary>
    /// Readahead size in bytes an iterator starts with before adaptive readahead
    /// grows it. 0 lets RocksDb choose.
    /// </summary>
    public ulong InitialAutoReadaheadSize
    {
        get => (ulong)NativeMethods.rocksdb_block_based_options_get_initial_auto_readahead_size(Handle);
        set => NativeMethods.rocksdb_block_based_options_set_initial_auto_readahead_size(Handle, (nuint)value);
    }

    /// <summary>Upper bound in bytes on how far adaptive readahead will grow.</summary>
    public ulong MaxAutoReadaheadSize
    {
        get => (ulong)NativeMethods.rocksdb_block_based_options_get_max_auto_readahead_size(Handle);
        set => NativeMethods.rocksdb_block_based_options_set_max_auto_readahead_size(Handle, (nuint)value);
    }

    /// <summary>
    /// Number of sequential file reads before adaptive readahead kicks in.
    /// </summary>
    public ulong NumFileReadsForAutoReadahead
    {
        get => NativeMethods.rocksdb_block_based_options_get_num_file_reads_for_auto_readahead(Handle);
        set => NativeMethods.rocksdb_block_based_options_set_num_file_reads_for_auto_readahead(Handle, value);
    }

    /// <summary>
    /// Bytes per bit of the read-amplification estimator. 0 disables it. Must be
    /// a power of two when set.
    /// </summary>
    public uint ReadAmpBytesPerBit
    {
        get => NativeMethods.rocksdb_block_based_options_get_read_amp_bytes_per_bit(Handle);
        set => NativeMethods.rocksdb_block_based_options_set_read_amp_bytes_per_bit(Handle, value);
    }

    /// <summary>If true, index blocks are compressed.</summary>
    public bool EnableIndexCompression
    {
        get => NativeMethods.rocksdb_block_based_options_get_enable_index_compression(Handle) != 0;
        set => NativeMethods.rocksdb_block_based_options_set_enable_index_compression(Handle, value ? (byte)1 : (byte)0);
    }

    /// <summary>
    /// If true, each compressed block is decompressed again and compared, so a
    /// broken compression library is caught at write time rather than at read
    /// time. Expensive.
    /// </summary>
    public bool VerifyCompression
    {
        get => NativeMethods.rocksdb_block_based_options_get_verify_compression(Handle) != 0;
        set => NativeMethods.rocksdb_block_based_options_set_verify_compression(Handle, value ? (byte)1 : (byte)0);
    }

    /// <summary>
    /// If true, filters are checksummed as they are built, catching corruption
    /// that happens during filter construction.
    /// </summary>
    public bool DetectFilterConstructCorruption
    {
        get => NativeMethods.rocksdb_block_based_options_get_detect_filter_construct_corruption(Handle) != 0;
        set => NativeMethods.rocksdb_block_based_options_set_detect_filter_construct_corruption(Handle, value ? (byte)1 : (byte)0);
    }

    /// <summary>
    /// If true, partitioned filters are stored independently of the index, so a
    /// filter partition need not match an index partition.
    /// </summary>
    public bool DecouplePartitionedFilters
    {
        get => NativeMethods.rocksdb_block_based_options_get_decouple_partitioned_filters(Handle) != 0;
        set => NativeMethods.rocksdb_block_based_options_set_decouple_partitioned_filters(Handle, value ? (byte)1 : (byte)0);
    }

    /// <summary>
    /// Fraction of a data block's space given to its hash table, when
    /// <see cref="DataBlockIndexType"/> is
    /// <see cref="RocksDbNet.DataBlockIndexType.BinarySearchAndHash"/>. Higher
    /// values trade space for faster point lookups.
    /// </summary>
    public double DataBlockHashTableUtilRatio
    {
        get => NativeMethods.rocksdb_block_based_options_get_data_block_hash_table_util_ratio(Handle);
        set => NativeMethods.rocksdb_block_based_options_set_data_block_hash_table_util_ratio(Handle, value);
    }

    /// <summary>Alignment in bytes of the super block. 0 disables alignment.</summary>
    public ulong SuperBlockAlignmentSize
    {
        get => (ulong)NativeMethods.rocksdb_block_based_options_get_super_block_alignment_size(Handle);
        set => NativeMethods.rocksdb_block_based_options_set_super_block_alignment_size(Handle, (nuint)value);
    }

    /// <summary>
    /// Space overhead RocksDb will accept, as a ratio, in exchange for super
    /// block alignment.
    /// </summary>
    public ulong SuperBlockAlignmentSpaceOverheadRatio
    {
        get => (ulong)NativeMethods.rocksdb_block_based_options_get_super_block_alignment_space_overhead_ratio(Handle);
        set => NativeMethods.rocksdb_block_based_options_set_super_block_alignment_space_overhead_ratio(Handle, (nuint)value);
    }

    /// <summary>
    /// Threshold at which blocks of uniformly sized entries get the compact
    /// uniform encoding.
    /// </summary>
    public double UniformCvThreshold
    {
        get => NativeMethods.rocksdb_block_based_options_get_uniform_cv_threshold(Handle);
        set => NativeMethods.rocksdb_block_based_options_set_uniform_cv_threshold(Handle, value);
    }

    /// <summary>
    /// Which indexes an SST is written with when a user-defined index factory
    /// is configured, and which one reads use by default. Experimental.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Default is <see cref="BlockBasedTableIndexMode.StandardDefault"/>, which
    /// with no factory configured behaves exactly like
    /// <see cref="BlockBasedTableIndexMode.StandardOnly"/>.
    /// <see cref="ReadOptions.ReadIndex"/> overrides the read choice per read.
    /// </para>
    /// <para>
    /// The getter reports the effective mode, which is what the deprecated
    /// <see cref="UseUdiAsPrimaryIndex"/> and <see cref="FailIfNoUdiOnOpen"/>
    /// resolve to until this is set. Once set, it wins over both of them
    /// whichever order they are set in, and setting it clears them.
    /// </para>
    /// </remarks>
    public BlockBasedTableIndexMode IndexMode
    {
        get => (BlockBasedTableIndexMode)NativeMethods.rocksdb_block_based_options_get_index_mode(Handle);
        set => NativeMethods.rocksdb_block_based_options_set_index_mode(Handle, (int)value);
    }

    /// <summary>
    /// If true, a configured user-defined index is used as the primary index
    /// rather than as an extra one.
    /// </summary>
    /// <remarks>
    /// Deprecated by RocksDb 11.14 in favour of <see cref="IndexMode"/>, where
    /// this is <see cref="BlockBasedTableIndexMode.CustomDefault"/>. Ignored
    /// once <see cref="IndexMode"/> has been set.
    /// </remarks>
    [Obsolete("Deprecated by RocksDb 11.14. Set IndexMode to BlockBasedTableIndexMode.CustomDefault instead.")]
    public bool UseUdiAsPrimaryIndex
    {
        get => NativeMethods.rocksdb_block_based_options_get_use_udi_as_primary_index(Handle) != 0;
        set => NativeMethods.rocksdb_block_based_options_set_use_udi_as_primary_index(Handle, value ? (byte)1 : (byte)0);
    }

    /// <summary>
    /// If true, opening a file that has no user-defined index fails instead of
    /// falling back to the built-in index.
    /// </summary>
    /// <remarks>
    /// Deprecated by RocksDb 11.14 in favour of <see cref="IndexMode"/>, where
    /// this is <see cref="BlockBasedTableIndexMode.StandardRequired"/>. Ignored
    /// once <see cref="IndexMode"/> has been set.
    /// </remarks>
    [Obsolete("Deprecated by RocksDb 11.14. Set IndexMode to BlockBasedTableIndexMode.StandardRequired instead.")]
    public bool FailIfNoUdiOnOpen
    {
        get => NativeMethods.rocksdb_block_based_options_get_fail_if_no_udi_on_open(Handle) != 0;
        set => NativeMethods.rocksdb_block_based_options_set_fail_if_no_udi_on_open(Handle, value ? (byte)1 : (byte)0);
    }

    /// <summary>
    /// Name of the user-defined index factory in use, or <c>null</c> when none is
    /// configured.
    /// </summary>
    public unsafe string? UserDefinedIndexFactoryName
    {
        get
        {
            byte* ptr = NativeMethods.rocksdb_block_based_options_get_user_defined_index_factory_name(Handle, out nuint length);
            return ptr is null ? null : NativeMethods.PtrToStringUTF8(ptr, length);
        }
    }

    /// <summary>
    /// Selects a user-defined index factory by its RocksDb configuration string.
    /// </summary>
    /// <exception cref="RocksDbException">The string does not name a known factory.</exception>
    public unsafe BlockBasedTableOptions SetUserDefinedIndexFactoryFromString(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        byte[] bytes = Encoding.UTF8.GetBytes(value);
        nint err = default;
        fixed (byte* p = bytes)
            NativeMethods.rocksdb_block_based_options_set_user_defined_index_factory_from_string(Handle, p, (nuint)bytes.Length, ref err);
        NativeMethods.ThrowOnError(err);
        return this;
    }

    /// <summary>Removes any user-defined index factory from these options.</summary>
    public BlockBasedTableOptions ClearUserDefinedIndexFactory()
    {
        NativeMethods.rocksdb_block_based_options_clear_user_defined_index_factory(Handle);
        return this;
    }

    /// <summary>
    /// Which top-level index blocks stay pinned in the block cache.
    /// </summary>
    /// <remarks>
    /// Write-only: RocksDb exposes no getter. Default is
    /// <see cref="RocksDbNet.PinningTier.Fallback"/>, which defers to the older
    /// boolean pinning options.
    /// </remarks>
    public PinningTier TopLevelIndexPinningTier
    {
        set => NativeMethods.rocksdb_block_based_options_set_top_level_index_pinning_tier(Handle, (int)value);
    }

    /// <summary>Which partitioned index and filter blocks stay pinned.</summary>
    /// <inheritdoc cref="TopLevelIndexPinningTier" path="/remarks"/>
    public PinningTier PartitionPinningTier
    {
        set => NativeMethods.rocksdb_block_based_options_set_partition_pinning_tier(Handle, (int)value);
    }

    /// <summary>Which unpartitioned index and filter blocks stay pinned.</summary>
    /// <inheritdoc cref="TopLevelIndexPinningTier" path="/remarks"/>
    public PinningTier UnpartitionedPinningTier
    {
        set => NativeMethods.rocksdb_block_based_options_set_unpartitioned_pinning_tier(Handle, (int)value);
    }

    protected override void DisposeHandle()
    {
        NativeMethods.rocksdb_block_based_options_destroy(Handle);
    }
}

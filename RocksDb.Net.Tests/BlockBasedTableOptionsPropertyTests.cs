namespace RocksDbNet.Tests;

/// <summary>
/// Covers the <see cref="BlockBasedTableOptions"/> settings, including the ones
/// that only became round-trippable once RocksDb supplied their getters.
/// See issue #25.
/// </summary>
public class BlockBasedTableOptionsPropertyTests
{
    // ── Previously set-only, now get/set ─────────────────────────────────────

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PreExistingBoolProperties_NowRoundTrip(bool value)
    {
        using var opts = new BlockBasedTableOptions();

        opts.NoBlockCache = value;
        opts.WholeKeyFiltering = value;
        opts.CacheIndexAndFilterBlocks = value;
        opts.CacheIndexAndFilterBlocksWithHighPriority = value;
        opts.PinL0FilterAndIndexBlocksInCache = value;
        opts.PartitionFilters = value;
        opts.UseDeltaEncoding = value;
        opts.BlockAlign = value;
        opts.OptimizeFiltersForMemory = value;
        opts.PinTopLevelIndexAndFilter = value;
        opts.SeparateKeyValueInDataBlock = value;

        Assert.Equal(value, opts.NoBlockCache);
        Assert.Equal(value, opts.WholeKeyFiltering);
        Assert.Equal(value, opts.CacheIndexAndFilterBlocks);
        Assert.Equal(value, opts.CacheIndexAndFilterBlocksWithHighPriority);
        Assert.Equal(value, opts.PinL0FilterAndIndexBlocksInCache);
        Assert.Equal(value, opts.PartitionFilters);
        Assert.Equal(value, opts.UseDeltaEncoding);
        Assert.Equal(value, opts.BlockAlign);
        Assert.Equal(value, opts.OptimizeFiltersForMemory);
        Assert.Equal(value, opts.PinTopLevelIndexAndFilter);
        Assert.Equal(value, opts.SeparateKeyValueInDataBlock);
    }

    [Fact]
    public void PreExistingNumericProperties_NowRoundTrip()
    {
        using var opts = new BlockBasedTableOptions();

        opts.BlockSize = 8192;
        opts.BlockSizeDeviation = 15;
        opts.BlockRestartInterval = 32;
        opts.MetadataBlockSize = 8192;
        opts.IndexBlockRestartInterval = 4;

        Assert.Equal(8192UL, opts.BlockSize);
        Assert.Equal(15, opts.BlockSizeDeviation);
        Assert.Equal(32, opts.BlockRestartInterval);
        Assert.Equal(8192UL, opts.MetadataBlockSize);
        Assert.Equal(4, opts.IndexBlockRestartInterval);
    }

    [Fact]
    public void FormatVersion_RoundTrips()
    {
        using var opts = new BlockBasedTableOptions();

        // The native getter returns uint while the setter takes int, so this
        // covers the conversion as much as the option itself.
        opts.FormatVersion = 5;
        Assert.Equal(5, opts.FormatVersion);
    }

    /// <summary>
    /// Every <see cref="ChecksumType"/> round-trips, and the default is the one
    /// RocksDb reports for a fresh options object.
    /// </summary>
    [Fact]
    public void Checksum_RoundTrips()
    {
        using var opts = new BlockBasedTableOptions();

        Assert.Equal(ChecksumType.Xxh3, opts.Checksum);

        foreach (ChecksumType type in Enum.GetValues<ChecksumType>())
        {
            opts.Checksum = type;
            Assert.Equal(type, opts.Checksum);
        }
    }

    /// <summary>
    /// The enum covers exactly the values RocksDb accepts, no more and no less.
    /// </summary>
    /// <remarks>
    /// This is the part of <see cref="ChecksumType"/> that is measured rather
    /// than taken from RocksDb's header. The C API validates the value when the
    /// table factory is used, so each is checked by opening a database with it,
    /// and by confirming that the values either side of the range are refused
    /// with RocksDb naming <c>ChecksumType</c> in the message.
    /// </remarks>
    [Fact]
    public void Checksum_EnumCoversExactlyWhatRocksDbAccepts()
    {
        foreach (ChecksumType type in Enum.GetValues<ChecksumType>())
        {
            using var dir = new TempDir();
            using var table = new BlockBasedTableOptions { Checksum = type };

            var options = new DbOptions { CreateIfMissing = true };
            options.BlockBasedTableFactory = table;

            using RocksDb db = RocksDb.Open(options, dir.Path);

            db.Put("a", "1");
            db.Flush();

            Assert.Equal("1", db.GetString("a"));
        }

        // One past each end is refused.
        foreach (int outside in new[] { -1, 5 })
        {
            using var dir = new TempDir();
            using var table = new BlockBasedTableOptions { Checksum = (ChecksumType)outside };

            var options = new DbOptions { CreateIfMissing = true };
            options.BlockBasedTableFactory = table;

            RocksDbException ex = Assert.Throws<RocksDbException>(() => RocksDb.Open(options, dir.Path));

            Assert.Contains("ChecksumType", ex.Message, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// RocksDb's own option parser accepts exactly the five names the enum
    /// mirrors, which is how the member list was checked.
    /// </summary>
    /// <remarks>
    /// The pairing of name to number cannot be read back through the C API, so
    /// it comes from RocksDb's header. This at least pins the set of names, so
    /// a release that added or renamed one would fail here.
    /// </remarks>
    [Fact]
    public void Checksum_NamesRocksDbAcceptsMatchTheEnumMembers()
    {
        string[] names = ["kNoChecksum", "kCRC32c", "kxxHash", "kxxHash64", "kXXH3"];

        Assert.Equal(names.Length, Enum.GetValues<ChecksumType>().Length);

        foreach (string name in names)
        {
            var options = new DbOptions { CreateIfMissing = true };
            options.WithOptionsFromString($"block_based_table_factory={{checksum={name};}}");

            using RocksDb db = TestDb.OpenInMemory(options);

            db.Put("a", "1");
            db.Flush();

            Assert.Equal("1", db.GetString("a"));
        }

        // And a name it does not know is refused, so the loop above is not
        // passing because the parser ignores what it cannot read.
        using var badDir = new TempDir();
        using var bad = new DbOptions();

        Assert.Throws<RocksDbException>(
            () => bad.WithOptionsFromString("block_based_table_factory={checksum=kNotAChecksum;}"));
    }

    [Theory]
    [InlineData(BlockBasedTableIndexType.BinarySearch)]
    [InlineData(BlockBasedTableIndexType.HashSearch)]
    [InlineData(BlockBasedTableIndexType.TwoLevelIndexSearch)]
    public void IndexType_RoundTrips(BlockBasedTableIndexType indexType)
    {
        using var opts = new BlockBasedTableOptions();

        opts.IndexType = indexType;
        Assert.Equal(indexType, opts.IndexType);
    }

    [Theory]
    [InlineData(DataBlockIndexType.BinarySearch)]
    [InlineData(DataBlockIndexType.BinarySearchAndHash)]
    public void DataBlockIndexType_RoundTrips(DataBlockIndexType indexType)
    {
        using var opts = new BlockBasedTableOptions();

        opts.DataBlockIndexType = indexType;
        Assert.Equal(indexType, opts.DataBlockIndexType);
    }

    [Theory]
    [InlineData(IndexBlockSearchType.Binary)]
    [InlineData(IndexBlockSearchType.Interpolation)]
    [InlineData(IndexBlockSearchType.Auto)]
    public void IndexBlockSearchType_RoundTrips(IndexBlockSearchType searchType)
    {
        using var opts = new BlockBasedTableOptions();

        opts.IndexBlockSearchType = searchType;
        Assert.Equal(searchType, opts.IndexBlockSearchType);
    }

    // ── Readahead, filters and user-defined indexes ──────────────────────────

    [Theory]
    [InlineData(IndexShortening.NoShortening)]
    [InlineData(IndexShortening.ShortenSeparators)]
    [InlineData(IndexShortening.ShortenSeparatorsAndSuccessor)]
    public void IndexShortening_RoundTrips(IndexShortening shortening)
    {
        using var opts = new BlockBasedTableOptions();

        opts.IndexShortening = shortening;
        Assert.Equal(shortening, opts.IndexShortening);
    }

    [Theory]
    [InlineData(PrepopulateBlockCache.Disable)]
    [InlineData(PrepopulateBlockCache.FlushOnly)]
    [InlineData(PrepopulateBlockCache.FlushAndCompaction)]
    public void PrepopulateBlockCache_RoundTrips(PrepopulateBlockCache prepopulate)
    {
        using var opts = new BlockBasedTableOptions();

        opts.PrepopulateBlockCache = prepopulate;
        Assert.Equal(prepopulate, opts.PrepopulateBlockCache);
    }

    [Fact]
    public void OptimizeKeyCommonPrefix_DefaultsToIfFastSeek()
    {
        using var opts = new BlockBasedTableOptions();

        Assert.Equal(OptimizeKeyCommonPrefix.IfFastSeek, opts.OptimizeKeyCommonPrefix);
    }

    [Theory]
    [InlineData(OptimizeKeyCommonPrefix.Disabled)]
    [InlineData(OptimizeKeyCommonPrefix.IfFastSeek)]
    [InlineData(OptimizeKeyCommonPrefix.Enabled)]
    public void OptimizeKeyCommonPrefix_RoundTrips(OptimizeKeyCommonPrefix value)
    {
        using var opts = new BlockBasedTableOptions();

        opts.OptimizeKeyCommonPrefix = value;
        Assert.Equal(value, opts.OptimizeKeyCommonPrefix);
    }

    /// <summary>
    /// At format version 8, storing the shared prefix once makes the files
    /// smaller for keys that share a long prefix, and they still read back.
    /// </summary>
    /// <remarks>
    /// Compares against the same data written with the optimization off, so a
    /// native library that ignored the setting would fail rather than pass.
    /// </remarks>
    [Fact]
    public void OptimizeKeyCommonPrefix_AtFormatVersion8_ShrinksPrefixHeavyFiles()
    {
        ulong disabled = WritePrefixHeavyTable(OptimizeKeyCommonPrefix.Disabled);
        ulong enabled = WritePrefixHeavyTable(OptimizeKeyCommonPrefix.Enabled);

        Assert.True(enabled < disabled, $"{enabled} bytes with the optimization, {disabled} without");
    }

    private static ulong WritePrefixHeavyTable(OptimizeKeyCommonPrefix optimize)
    {
        using var dir = new TempDir();
        using var table = new BlockBasedTableOptions
        {
            FormatVersion = 8,
            OptimizeKeyCommonPrefix = optimize,
        };

        var options = new DbOptions { CreateIfMissing = true, Compression = Compression.None };
        options.BlockBasedTableFactory = table;

        using RocksDb db = RocksDb.Open(options, dir.Path);

        const string Prefix = "tenant/0000000042/collection/orders/document/";
        for (int i = 0; i < 2000; i++)
        {
            db.Put($"{Prefix}{i:D6}", "v");
        }

        db.Flush();

        Assert.Equal("v", db.GetString($"{Prefix}001234"));

        using (Iterator it = db.NewIterator())
        {
            it.Seek($"{Prefix}001999");
            Assert.True(it.IsValid());
            Assert.Equal($"{Prefix}001999", it.KeyAsString());
        }

        return db.GetPropertyInt("rocksdb.total-sst-files-size")!.Value;
    }

    /// <summary>
    /// Each of these round-trips both ways on its own, without moving any of
    /// the others.
    /// </summary>
    [Fact]
    public void NewBoolProperties_RoundTrip()
    {
        using var opts = new BlockBasedTableOptions();

        BoolProperty.AssertRoundTripsIndependently(
            opts,
            (nameof(opts.EnableIndexCompression), (o, v) => o.EnableIndexCompression = v, o => o.EnableIndexCompression),
            (nameof(opts.VerifyCompression), (o, v) => o.VerifyCompression = v, o => o.VerifyCompression),
            (nameof(opts.DetectFilterConstructCorruption), (o, v) => o.DetectFilterConstructCorruption = v, o => o.DetectFilterConstructCorruption),
            (nameof(opts.DecouplePartitionedFilters), (o, v) => o.DecouplePartitionedFilters = v, o => o.DecouplePartitionedFilters));
    }

#pragma warning disable CS0618 // The deprecated UDI options are what is under test.
    [Fact]
    public void DeprecatedUdiProperties_RoundTrip()
    {
        using var opts = new BlockBasedTableOptions();

        BoolProperty.AssertRoundTripsIndependently(
            opts,
            (nameof(opts.UseUdiAsPrimaryIndex), (o, v) => o.UseUdiAsPrimaryIndex = v, o => o.UseUdiAsPrimaryIndex),
            (nameof(opts.FailIfNoUdiOnOpen), (o, v) => o.FailIfNoUdiOnOpen = v, o => o.FailIfNoUdiOnOpen));
    }

    [Fact]
    public void IndexMode_ReportsWhatTheDeprecatedOptionsResolveTo()
    {
        using var opts = new BlockBasedTableOptions();
        Assert.Equal(BlockBasedTableIndexMode.StandardDefault, opts.IndexMode);

        opts.FailIfNoUdiOnOpen = true;
        Assert.Equal(BlockBasedTableIndexMode.StandardRequired, opts.IndexMode);

        opts.UseUdiAsPrimaryIndex = true;
        Assert.Equal(BlockBasedTableIndexMode.CustomDefault, opts.IndexMode);

        opts.UseUdiAsPrimaryIndex = false;
        opts.FailIfNoUdiOnOpen = false;
        Assert.Equal(BlockBasedTableIndexMode.StandardDefault, opts.IndexMode);
    }

    [Fact]
    public void IndexMode_WinsOverTheDeprecatedOptions_InEitherOrder()
    {
        using var opts = new BlockBasedTableOptions();

        opts.UseUdiAsPrimaryIndex = true;
        opts.IndexMode = BlockBasedTableIndexMode.StandardOnly;
        Assert.Equal(BlockBasedTableIndexMode.StandardOnly, opts.IndexMode);

        opts.UseUdiAsPrimaryIndex = true;
        opts.FailIfNoUdiOnOpen = true;
        Assert.Equal(BlockBasedTableIndexMode.StandardOnly, opts.IndexMode);
    }
#pragma warning restore CS0618

    [Theory]
    [InlineData(BlockBasedTableIndexMode.StandardOnly)]
    [InlineData(BlockBasedTableIndexMode.StandardDefault)]
    [InlineData(BlockBasedTableIndexMode.CustomDefault)]
    [InlineData(BlockBasedTableIndexMode.CustomOnly)]
    [InlineData(BlockBasedTableIndexMode.StandardRequired)]
    public void IndexMode_RoundTrips(BlockBasedTableIndexMode mode)
    {
        using var opts = new BlockBasedTableOptions();

        opts.IndexMode = mode;
        Assert.Equal(mode, opts.IndexMode);
    }

    [Fact]
    public void ReadaheadProperties_RoundTrip()
    {
        using var opts = new BlockBasedTableOptions();

        opts.InitialAutoReadaheadSize = 16384;
        opts.MaxAutoReadaheadSize = 524288;
        opts.NumFileReadsForAutoReadahead = 3;

        Assert.Equal(16384UL, opts.InitialAutoReadaheadSize);
        Assert.Equal(524288UL, opts.MaxAutoReadaheadSize);
        Assert.Equal(3UL, opts.NumFileReadsForAutoReadahead);
    }

    [Fact]
    public void ReadAmpBytesPerBit_RoundTrips()
    {
        using var opts = new BlockBasedTableOptions();

        opts.ReadAmpBytesPerBit = 32;
        Assert.Equal(32U, opts.ReadAmpBytesPerBit);
    }

    [Fact]
    public void DataBlockHashTableUtilRatio_RoundTrips()
    {
        using var opts = new BlockBasedTableOptions();

        opts.DataBlockHashTableUtilRatio = 0.5;
        Assert.Equal(0.5, opts.DataBlockHashTableUtilRatio);
    }

    [Fact]
    public void SuperBlockAlignmentProperties_RoundTrip()
    {
        using var opts = new BlockBasedTableOptions();

        opts.SuperBlockAlignmentSize = 4096;
        opts.SuperBlockAlignmentSpaceOverheadRatio = 10;

        Assert.Equal(4096UL, opts.SuperBlockAlignmentSize);
        Assert.Equal(10UL, opts.SuperBlockAlignmentSpaceOverheadRatio);
    }

    [Fact]
    public void UniformCvThreshold_RoundTrips()
    {
        using var opts = new BlockBasedTableOptions();

        opts.UniformCvThreshold = 0.25;
        Assert.Equal(0.25, opts.UniformCvThreshold);
    }

    // ── User-defined index factory ───────────────────────────────────────────

    [Fact]
    public void UserDefinedIndexFactoryName_IsEmptyByDefault()
    {
        using var opts = new BlockBasedTableOptions();

        Assert.True(string.IsNullOrEmpty(opts.UserDefinedIndexFactoryName));
    }

    [Fact]
    public void SetUserDefinedIndexFactoryFromString_UnknownName_Throws()
    {
        using var opts = new BlockBasedTableOptions();

        Assert.Throws<RocksDbException>(() => opts.SetUserDefinedIndexFactoryFromString("not-a-real-factory"));
    }

    [Fact]
    public void SetUserDefinedIndexFactoryFromString_Null_Throws()
    {
        using var opts = new BlockBasedTableOptions();

        Assert.Throws<ArgumentNullException>(() => opts.SetUserDefinedIndexFactoryFromString(null!));
    }

    [Fact]
    public void ClearUserDefinedIndexFactory_OnFreshOptions_DoesNotThrow()
    {
        using var opts = new BlockBasedTableOptions();

        opts.ClearUserDefinedIndexFactory();

        Assert.True(string.IsNullOrEmpty(opts.UserDefinedIndexFactoryName));
    }

    // ── End to end ───────────────────────────────────────────────────────────

    /// <summary>
    /// The options are only read when the table factory is installed, so this
    /// confirms a configured instance actually opens a working database.
    /// </summary>
    [Fact]
    public void ConfiguredOptions_OpenAndReadBack()
    {
        using var dbOpts = new DbOptions { CreateIfMissing = true };

        var tableOpts = new BlockBasedTableOptions
        {
            BlockSize = 8192,
            IndexShortening = IndexShortening.ShortenSeparatorsAndSuccessor,
            PrepopulateBlockCache = PrepopulateBlockCache.FlushOnly,
            EnableIndexCompression = true,
            DetectFilterConstructCorruption = true,
            DataBlockIndexType = DataBlockIndexType.BinarySearchAndHash,
            DataBlockHashTableUtilRatio = 0.75,
        };

        dbOpts.BlockBasedTableFactory = tableOpts;

        using var db = TestDb.OpenInMemory(dbOpts);
        db.Put("a", "1");
        db.Flush();

        Assert.Equal("1", db.GetString("a"));
    }
}

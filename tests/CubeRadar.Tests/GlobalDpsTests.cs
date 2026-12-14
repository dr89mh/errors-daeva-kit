using DpsMeter.Meter;

namespace CubeRadar.Tests;

/// <summary>The worldwide DPS comparison: NotMeter's index and boards read, a DPS placed on a board.</summary>
public class GlobalDpsTests
{
    // the shape of NotMeter's files (shortened): a pointer to the index, the index, a board
    private const string Latest = """
        {"manifestPath":"data/global-cp-manifest.json","indexPath":"data/notmeter-global-cp-ranking-v1.json","generatedAt":1794872361,
         "expandedV2":{"indexPath":"data/notmeter-global-cp-ranking-expanded-v2.json"},
         "compressedV5":{"schema":"notmeter-global-cp-compressed-latest-v1","generatedAt":1797250122,
                         "indexPath":"data/notmeter-global-cp-ranking-expanded-v5.json"}}
        """;

    private const string Index = """
        {"schema":"notmeter-global-cp-ranking-v1","serviceRegion":"WW","cpMinimum":150000,"cpStep":25000,
         "boards":[
          {"id":"a","period":"all","bossKey":"global-rudra-hard:2300290","job":"살성","cpMinimum":225000,"participants":424,
           "path":"data/global-cp/v5/boards/a.json.gz","sha256":"x1","decodedSha256":"d1"},
          {"id":"b","period":"weekly","bossKey":"global-rudra-hard:2300290","job":"살성","cpMinimum":225000,"participants":192,
           "path":"data/global-cp/v5/boards/b.json.gz","sha256":"x2"},
          {"id":"c","period":"all","bossKey":"global-rudra-hard:2300290","job":"살성","cpMinimum":200000,"participants":12,
           "path":"data/global-cp/v5/boards/c.json.gz","sha256":"x3"},
          {"id":"d","period":"all","bossKey":"global-rudra-hard:all","job":"살성","cpMinimum":225000,"participants":900,
           "path":"data/global-cp/v5/views/d.json.gz","sha256":"x4"},
          {"id":"e","period":"all","bossKey":"global-fire-temple-hard:2320311","job":"알수없음","cpMinimum":225000,"participants":50,
           "path":"data/global-cp/v5/boards/e.json.gz","sha256":"x5"}],
         "aggregateViews":[
          {"id":"f","period":"all","bossKey":"global-rudra-hard:2300290","job":"살성","cpMinimum":0,"participants":1208,
           "path":"data/global-cp/v5/views/f.json.gz"}],
         "eventBoards":[
          {"id":"g","period":"all","bossKey":"global-erosion-purifier:2301207","job":"검성","cpMinimum":200000,"participants":21,
           "path":"data/global-cp/v5/boards/g.json.gz","sha256":"x7"}]}
        """;

    private const string Board = """
        {"schema":"notmeter-global-cp-board-v1","period":"all","bossKey":"global-rudra-hard:2300290","job":"살성",
         "cpMinimum":225000,"cpMaximumExclusive":250000,"participants":10,"top10Dps":90000,
         "distribution":[[90000.5,1],[80000,1],[70000,2],[60000,3],[50000,2],[40000,1]],"top":[]}
        """;

    [Fact]
    public void The_newest_index_of_the_pointer()
    {
        Assert.Equal("data/notmeter-global-cp-ranking-expanded-v5.json", NotMeterFiles.IndexPath(Latest));
        Assert.Null(NotMeterFiles.IndexPath("not json"));
        Assert.Null(NotMeterFiles.IndexPath("{}"));
    }

    [Fact]
    public void Index_boards_by_boss_class_and_cp()
    {
        var index = NotMeterFiles.ParseIndex(Index);
        // the views over all bosses / all CP and unknown classes are left out
        Assert.Equal(["a", "b", "c", "g"], index.Select(b => Path.GetFileNameWithoutExtension(Path.GetFileNameWithoutExtension(b.Path))));
        var a = index[0];
        Assert.Equal(new BoardRef(false, 2300290, 13, 225_000, 250_000, 424, "data/global-cp/v5/boards/a.json.gz", "d1"), a);
        Assert.Equal(11, index[3].Class); // Gladiator, an event boss

        Assert.Equal(a, NotMeterFiles.Find(index, 2300290, 13, 244_800));
        Assert.Equal(a, NotMeterFiles.Find(index, 2300290, 13, 225_000));
        Assert.Equal("data/global-cp/v5/boards/b.json.gz", NotMeterFiles.Find(index, 2300290, 13, 230_000, weekly: true)?.Path);
        Assert.Null(NotMeterFiles.Find(index, 2300290, 13, 250_000)); // no board for 250k
        Assert.Null(NotMeterFiles.Find(index, 2300290, 13, 210_000)); // 12 players: too few
        Assert.Null(NotMeterFiles.Find(index, 2300290, 14, 230_000)); // no Ranger board
        Assert.Null(NotMeterFiles.Find(index, 2300290, 13, 0));       // CP unknown
        Assert.Empty(NotMeterFiles.ParseIndex("[]"));
        Assert.Empty(NotMeterFiles.ParseIndex("""{"boards":[1, "x", null]}"""));
    }

    [Fact]
    public void A_dps_on_a_board()
    {
        var r = NotMeterFiles.ParseIndex(Index)[0];
        var board = NotMeterFiles.ParseBoard(Board, r);
        Assert.NotNull(board);
        Assert.Equal(10, board.Players);
        Assert.Equal(250_000, board.CpTo);
        // better than: the players with a lower best kill
        Assert.Equal(0, board.BetterThan(40_000));
        Assert.Equal(0.1, board.BetterThan(45_000), 6);
        Assert.Equal(0.3, board.BetterThan(60_000), 6);
        Assert.Equal(0.6, board.BetterThan(65_000), 6);
        Assert.Equal(1.0, board.BetterThan(100_000), 6);
        Assert.Equal(60_000, board.Quantile(0.5));
        Assert.Equal(70_000, board.Quantile(0.75));
        Assert.Equal(80_000, board.Quantile(0.9));

        var rank = board.Rank(63_834);
        Assert.Equal(60, rank.Percent);
        Assert.Equal((60_000.0, 70_000.0, 80_000.0, 10), (rank.Median, rank.Top25, rank.Top10, rank.Players));
        Assert.Equal("225–250k CP", rank.CpBand);
        Assert.Equal(100, board.Rank(100_000).Percent);
        Assert.Null(NotMeterFiles.ParseBoard("""{"distribution":[]}""", r));
        Assert.Null(NotMeterFiles.ParseBoard("broken", r));
        Assert.Null(NotMeterFiles.ParseBoard("[1, 2]", r));
    }

    [Fact]
    public void Classes_from_their_korean_names()
    {
        Assert.Equal([11, 12, 13, 14, 15, 16, 17, 18],
            new[] { "검성", "수호성", "살성", "궁성", "마도성", "정령성", "치유성", "호법성" }.Select(NotMeterFiles.ClassOf));
        Assert.Equal(0, NotMeterFiles.ClassOf("Brawler"));
    }
}

using ClubN1MM.Server.Data;
using ClubN1MM.Shared;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ClubN1MM.Server.Tests;

/// <summary>
/// T14 C5：packages.sha256 有 UNIQUE，而 DataPackageService.RecordDistribution 是
/// 「FindBySha256 → 没有就 InsertWithFiles」两段。两段各自在引擎锁里原子，合起来不是：
/// 两个并发刷新都能在"查"时看到空，后到的那个 INSERT 撞 UNIQUE → 500。
///
/// 修法是把"落行"本身变成冲突即复用（INSERT … ON CONFLICT(sha256) DO NOTHING 后回读）。
/// 这些用例在仓储层钉死它 —— 那一层是唯一能确定性复现冲突的地方
/// （服务层的查-插之间要靠时序才撞得上）。
/// </summary>
[TestClass]
public sealed class PackageRepositoryTests
{
    private static readonly DateTimeOffset MondayNoon = new(2026, 11, 9, 12, 0, 0, TimeSpan.Zero);

    private static string Sha(char fill) => new(fill, 64);

    /// <summary>一代数据包的清单（形状取自 R1 实测的两个文件名）。</summary>
    private static PackageFile[] UnitFiles() =>
    [
        new("wl_cty.dat", Sha('b')),
        new("MASTER.SCP", Sha('c')),
    ];

    [TestMethod]
    public void AC3_inserting_the_same_generation_twice_reuses_the_existing_row()
    {
        using var temp = new RepositoryTemp();
        var repository = new PackageRepository(temp.Database);

        var first = repository.InsertWithFiles(
            PackageKind.Data,
            "cty=20261023;scp=2026.10.30",
            Sha('a'),
            size: 100,
            "wl_cty.dat+MASTER.SCP",
            "第一代",
            UnitFiles(),
            PackageRepository.SystemUploaderId,
            MondayNoon);

        // 模拟"另一个并发的刷新已经落了同一代"：RecordDistribution 的查-插之间被插队。
        // 旧实现走到这里就抛 UNIQUE（线上是 500）。
        var second = repository.InsertWithFiles(
            PackageKind.Data,
            "cty=20261101;scp=2026.11.05",
            Sha('a'),
            size: 999,
            "别的文件名",
            "第二代（不该覆盖）",
            [new PackageFile("wl_cty.dat", Sha('d'))],
            PackageRepository.SystemUploaderId,
            MondayNoon.AddMinutes(5));

        // 两个返回值必须是**库里那一条**的两个副本（不能是"第二次被吞成 0 行、然后编一个假包"）
        Assert.AreEqual(first.Id, second.Id, "同一代数据包只能有一个 package id（AC4：不能只是『第二次被吞』）");

        var dataPackages = repository.ListByKind(PackageKind.Data);
        Assert.AreEqual(1, dataPackages.Count, "kind=data 必须仍然只有一条");
        Assert.AreEqual(first.Id, dataPackages[0].Id, "唯一那条就是第一次落的那条");

        // 强证据：返回的是**已存在行**，而不是本次调用构造的那一行
        Assert.AreEqual("第一代", second.Notes, "第二次的 notes 不得覆盖已有行");
        Assert.AreEqual("cty=20261023;scp=2026.10.30", second.Version, "第二次的 version 不得覆盖已有行");
        Assert.AreEqual(100L, second.Size, "第二次的 size 不得覆盖已有行");
        Assert.AreEqual("wl_cty.dat+MASTER.SCP", second.Filename, "第二次的 filename 不得覆盖已有行");
        Assert.AreEqual(first.UploadedAt, second.UploadedAt, "uploaded_at 仍是最早那次");
        Assert.AreEqual(PackageKind.Data, second.Kind);
        Assert.AreEqual(PackageState.Draft, second.State);
    }

    [TestMethod]
    public void AC3_the_existing_rows_file_list_is_not_overwritten_by_the_late_comer()
    {
        using var temp = new RepositoryTemp();
        var repository = new PackageRepository(temp.Database);

        var first = repository.InsertWithFiles(
            PackageKind.Data,
            "cty=20261023;scp=2026.10.30",
            Sha('a'),
            size: 100,
            "wl_cty.dat+MASTER.SCP",
            "第一代",
            UnitFiles(),
            PackageRepository.SystemUploaderId,
            MondayNoon);

        repository.InsertWithFiles(
            PackageKind.Data,
            "cty=20261101",
            Sha('a'),
            size: 999,
            "别的",
            "第二代",
            [new PackageFile("wl_cty.dat", Sha('d'))],
            PackageRepository.SystemUploaderId,
            MondayNoon.AddMinutes(5));

        // 清单描述的是**被落下的那一代**：晚到者不许用自己的内容改写它
        // （否则客户端会拿到错位的 files[]）
        CollectionAssert.AreEquivalent(
            new[] { $"wl_cty.dat {Sha('b')}", $"MASTER.SCP {Sha('c')}" },
            repository.ListFiles(first.Id).Select(file => $"{file.Filename} {file.Sha256}").ToArray(),
            "已有包的清单必须原样保留");
    }

    [TestMethod]
    public void AC3_a_fresh_generation_still_inserts_normally()
    {
        // 反向保险：冲突即复用不能宽到把"真的新一代"也吞掉
        using var temp = new RepositoryTemp();
        var repository = new PackageRepository(temp.Database);

        var first = repository.InsertWithFiles(
            PackageKind.Data, "cty=20261023", Sha('a'), 100, "f1", "第一代", UnitFiles(),
            PackageRepository.SystemUploaderId, MondayNoon);

        var second = repository.InsertWithFiles(
            PackageKind.Data, "cty=20261101", Sha('e'), 200, "f2", "第二代", UnitFiles(),
            PackageRepository.SystemUploaderId, MondayNoon.AddMinutes(5));

        Assert.AreNotEqual(first.Id, second.Id, "不同摘要就是新一代包，必须新落一行");
        Assert.AreEqual(2, repository.ListByKind(PackageKind.Data).Count);
        Assert.AreEqual("第二代", repository.FindById(second.Id)!.Notes);
    }

    /// <summary>一套独立的临时库（建表 + 打开），只给本文件用。</summary>
    private sealed class RepositoryTemp : IDisposable
    {
        private readonly string _root;

        public RepositoryTemp()
        {
            _root = Path.Combine(Path.GetTempPath(), "clubn1mm-t14-c5-" + Guid.NewGuid().ToString("n"));
            Directory.CreateDirectory(_root);
            Database = SqliteDatabase.Open(Path.Combine(_root, "clubn1mm.db"));
            Schema.Apply(Database);
        }

        public ISqliteEngine Database { get; }

        public void Dispose()
        {
            Database.Dispose();
            try
            {
                Directory.Delete(_root, recursive: true);
            }
            catch (IOException)
            {
                // 临时目录清理失败不影响测试结论
            }
        }
    }
}

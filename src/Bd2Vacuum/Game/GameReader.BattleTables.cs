#if BATTLE_PROBE
using System.Data;
using gamfs;
using Google.Protobuf;
using Newtonsoft.Json;
using Proto.Design.common;
using Proto.Net;
using Database = ὩὠὪὧὦὤὣὯὩὨὠ;
using DbFiles = ὪὯὥὤὭὧὭὢὦὭὥ;
using Deck = Proto.Design.pack1.BattleDeckTable;

namespace Bd2Vacuum.Game;

internal sealed partial class GameReader
{
    private static IEnumerable<object> DeckRows(int pack, IEnumerable<Deck> decks) =>
        decks.Select(d => new { Pack = pack, d.Id, d.CharId, d.CostumeId, d.CostumeId2, d.CostumeUseType,
            d.DeathTimeStartTurnPvE, d.Position, d.Sequence, d.Level, d.HealthRate, d.DamageRate });

    internal static void ExportBattleTables()
    {
        var raw = Singleton<RawDataManager>.m_Instance ?? throw new InvalidOperationException("游戏数据尚未加载");
        var pack = TravelPack() ?? throw new InvalidOperationException("请等待章节地图加载完成");
        var decks = raw.CheckExistDataTableInDB(Database.DB_PACK, nameof(BattleDeckTable))
            ? raw.GetTableList<Deck>(Database.DB_PACK, nameof(BattleDeckTable), pack.Id) : null;
        WriteTables(raw, pack.Id, DeckRows(pack.Id, decks ?? []).ToList(), null);
    }

    // 每帧至多读取一个本地章节。跨帧仅保留已取出的配置，所有连接在本帧内归还。
    internal static IEnumerator<int> ExportAllBattleTables()
    {
        var raw = Singleton<RawDataManager>.m_Instance ?? throw new InvalidOperationException("游戏数据尚未加载");
        var network = Singleton<BDNetwork.NetworkManager>.m_Instance;
        if (network == null || network.GetGameDataMode(true) != BDNetwork.NetworkManager.ὣὠὮὢὢὠὦὥὫὬὮ.ServerGameData)
            throw new InvalidOperationException("本地章节数据尚未就绪");
        var directory = network.GetPachedGameDataPath();
        if (!Directory.Exists(directory)) throw new DirectoryNotFoundException("未找到本地章节数据目录");
        string current = raw.GetDBName(Database.DB_PACK).ὪὫὡὭὣὡὭὭὧὠὦ;
        raw.GetSQLite(current, out var original);
        if (original?.ὫὯὭὬὮὡὠὯὩὩὮ != ConnectionState.Open) throw new InvalidOperationException("请等待章节地图加载完成");
        void CheckScene()
        {
            var app = Singleton<AppManager>.m_Instance;
            if (app == null || app.IsActiveUILoading() || raw != Singleton<RawDataManager>.m_Instance ||
                raw.GetDBName(Database.DB_PACK).ὪὫὡὭὣὡὭὭὧὠὦ != current ||
                !raw.GetSQLite(current, out var active) || !ReferenceEquals(active, original) ||
                active.ὫὯὭὬὮὡὠὯὩὩὮ != ConnectionState.Open)
                throw new InvalidOperationException("场景或章节正在变化，已停止导表");
        }
        CheckScene();
        var chapters = raw.GetTableList<PackTable>(Database.DB_COMMON, nameof(PackTable))
            .Where(p => p.Id > 0).OrderBy(p => p.Id).ToArray();
        if (chapters.Length == 0) throw new InvalidDataException("章节表为空");
        var packs = new List<object>();
        var decks = new List<object>();
        foreach (var pack in chapters)
        {
            CheckScene();
            int start = decks.Count;
            string? error = null;
            string status;
            try { status = ReadPack(raw, directory, current, pack.Id, decks); }
            catch (Exception ex) { status = "error"; error = ex.Message; }
            packs.Add(new { pack.Id, kind = ((Define_PackType)pack.PackType).ToString(), status, error, count = decks.Count - start });
            yield return pack.Id;
        }
        CheckScene();
        WriteTables(raw, null, decks, packs);
    }

    private static string ReadPack(RawDataManager raw, string directory, string current, int id, List<object> decks)
    {
        var option = raw.GetDBName(Database.DB_PACK, id);
        var name = option.ὪὫὡὭὣὡὭὭὧὠὦ;
        if (!File.Exists(Path.Combine(directory, DbFiles.ὤὧὧὤὤὪὤὪὥὣὬ(name)))) return "missing";
        raw.GetSQLite(name, out var existing);
        var state = existing?.ὫὯὭὬὮὡὠὯὩὩὮ ?? ConnectionState.Closed;
        if (state is not (ConnectionState.Open or ConnectionState.Closed))
            throw new InvalidOperationException("已有章节连接未就绪");
        if (state != ConnectionState.Open && name == current) throw new InvalidOperationException("当前章节未连接");
        try
        {
            if (state == ConnectionState.Closed)
            {
                // 1218 的 DB_PACK 在 ServerGameData 模式下同步连接本地文件。
                bool loaded = false;
                raw.DBLoad(option, () => loaded = true);
                if (!loaded) throw new InvalidOperationException("章节库未同步加载");
            }
            var rows = raw.GetTableList<Deck>(Database.DB_PACK, nameof(BattleDeckTable), id);
            if (rows == null) throw new InvalidDataException("无法读取编队表");
            if (rows.Count == 0) return "empty";
            decks.AddRange(DeckRows(id, rows).ToArray());
            return "ok";
        }
        finally
        {
            if (state == ConnectionState.Closed)
            {
                raw.DisconnectionDB(name);
                // 客户端可能保留上次访问的已关闭连接，重新加载会替换该对象。
                if (existing != null) raw.SetSQLite(name, existing);
            }
        }
    }

    private static void WriteTables(RawDataManager raw, int? pack, List<object> decks, List<object>? packs)
    {
        var missing = new List<string>();
        IEnumerable<T> Rows<T>() where T : IMessage<T>, new()
        {
            var name = typeof(T).Name;
            var rows = raw.GetTableList<T>(Database.DB_COMMON, name);
            if (rows is { Count: > 0 }) return rows;
            missing.Add(name);
            return Array.Empty<T>();
        }

        var suffix = packs == null ? "" : "-all";
        var path = Path.Combine(ProbePaths.Directory, $"tables-{ProbePaths.GameVersion}{suffix}.json");
        var temp = path + ".tmp";
        try
        {
            using (var output = File.CreateText(temp))
            using (var json = new JsonTextWriter(output))
            {
                var serializer = JsonSerializer.CreateDefault();
                void Write(string name, object value)
                {
                    json.WritePropertyName(name);
                    serializer.Serialize(json, value);
                }
                json.WriteStartObject();
                Write("schema", packs == null ? 1 : 2);
                Write("gameVersion", ProbePaths.GameVersion);
                Write("gameMvid", typeof(RawDataManager).Module.ModuleVersionId);
                if (packs != null) Write("packs", packs);
                else Write("pack", pack!.Value);
                Write("characters", Rows<CharTable>().Select(c => new { c.Id, c.Type, c.UniqueCharId,
                    c.DefaultCostumeId, c.Element, stats = c.Type == 5 ? BattleSnapshot.SpawnStats(c) : null }));
                Write("costumes", Rows<CostumeTable>().Select(c => new { c.Id, c.UseUniqueCharId, c.SkillGroupId,
                    c.AttackType, c.AttackRange, c.AttackRangeCount, c.TargetType, c.SpAttackAddCount, c.NorSubAttackBuffId }));
                Write("skills", Rows<SkillTable>().Select(s => new { s.GroupId, s.Id, s.SpReqCount, s.Cooldown, s.SkillUseRate,
                    s.AttackRange, s.AttackRangeCount, s.TargetType, s.MainTargetType, s.RepeatCount, s.BuffId }));
                Write("effects", Rows<BuffTable>().Select(e => new { e.Id, e.ClassType, e.SubType, e.BuffTurn, e.StatType,
                    e.BuffCountType, e.OverLapCount, e.OverLapMax, e.OverLapRedeucePerTurn, e.BuffValue, e.MagicValue,
                    e.OwnerType, e.AddBuffId, e.BuffApplyType, e.ConditionAddBuffId, e.BuffConditionId,
                    e.BuffType, e.BuffMakerType, groups = e.BuffGroup, immunity = BattleSnapshot.Immunity(e) }));
                Write("conditions", Rows<BuffConditionTable>());
                Write("fields", Rows<BattleFieldBuffTable>().Select(f => new { f.Id, f.TeamType, f.BuffID }));
                Write("bursts", Rows<CostumeBurstTable>().Select(b => new { b.GroupId, b.Id, b.SpReqCount,
                    b.ModifyAttackRange, b.ModifyAttackRangeCount, b.ModifyRepeatCount, b.CooldownDecreaseValue,
                    b.ModifyAttackType, b.ModifyValue, b.ValueType, b.BuffOrder, b.BuffPriority, b.BurstBuff }));
                if (decks.Count == 0) missing.Add(nameof(BattleDeckTable));
                Write("decks", decks);
                Write("missing", missing);
                json.WriteEndObject();
            }
            if (File.Exists(path)) File.Replace(temp, path, null);
            else File.Move(temp, path);
        }
        finally { File.Delete(temp); }
    }
}
#endif

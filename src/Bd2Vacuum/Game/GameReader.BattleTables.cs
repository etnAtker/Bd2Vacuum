#if BATTLE_PROBE
using System.Data;
using gamfs;
using Google.Protobuf;
using Newtonsoft.Json;
using Proto.Design.common;
using Proto.Net;
using Database = ὤὪὬὫὤὤὤὧὢὣὭ;
using DbFiles = ὨὬὬὤὧὫὩὤὯὦὢ;
using Deck = Proto.Design.pack1.BattleDeckTable;

namespace Bd2Vacuum.Game;

internal sealed partial class GameReader
{
    internal static void ExportCostumeImmunity()
    {
        var raw = Singleton<RawDataManager>.m_Instance ?? throw new InvalidOperationException("游戏数据尚未加载");
        var costumes = raw.GetTableList<CostumeTable>(Database.DB_COMMON, nameof(CostumeTable));
        if (costumes is not { Count: > 0 }) throw new InvalidDataException("缺少服装表");
        var rows = costumes.Select(c => new { c.Id, immunity = BattleSnapshot.Immunity(c.BuffImmuneGroupID) });
        File.WriteAllText(Path.Combine(ProbePaths.Directory, $"immunity-{ProbePaths.GameVersion}.json"),
            JsonConvert.SerializeObject(new { gameMvid = typeof(RawDataManager).Module.ModuleVersionId, costumes = rows }));
    }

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
        if (network == null || network.GetGameDataMode(true) != BDNetwork.NetworkManager.ὡὩὦὦὨὠὬὤὮὥὧ.ServerGameData)
            throw new InvalidOperationException("本地章节数据尚未就绪");
        var directory = network.GetPachedGameDataPath();
        if (!Directory.Exists(directory)) throw new DirectoryNotFoundException("未找到本地章节数据目录");
        string current = raw.GetDBName(Database.DB_PACK).ὭὩὭὨὧὪὧὨὮὫὥ;
        raw.GetSQLite(current, out var original);
        if (original?.ὡὨὩὧὣὠὥὠὯὫὭ != ConnectionState.Open) throw new InvalidOperationException("请等待章节地图加载完成");
        void CheckScene()
        {
            var app = Singleton<AppManager>.m_Instance;
            if (app == null || app.IsActiveUILoading() || raw != Singleton<RawDataManager>.m_Instance ||
                raw.GetDBName(Database.DB_PACK).ὭὩὭὨὧὪὧὨὮὫὥ != current ||
                !raw.GetSQLite(current, out var active) || !ReferenceEquals(active, original) ||
                active.ὡὨὩὧὣὠὥὠὯὫὭ != ConnectionState.Open)
                throw new InvalidOperationException("场景或章节正在变化，已停止导表");
        }
        CheckScene();
        var chapters = raw.GetTableList<PackTable>(Database.DB_COMMON, nameof(PackTable))
            .Where(p => p.Id > 0).OrderBy(p => p.Id).ToArray();
        if (chapters.Length == 0) throw new InvalidDataException("章节表为空");
        var packs = new List<object>();
        var decks = new List<object>();
        var quests = new List<object>();
        foreach (var pack in chapters)
        {
            CheckScene();
            int start = decks.Count;
            string? error = null;
            string status;
            try { status = ReadPack(raw, directory, current, pack.Id, decks); }
            catch (Exception ex) { status = "error"; error = ex.Message; }
            if ((Define_PackType)pack.PackType == Define_PackType.PackChar && status == "ok")
            {
                string name = $"QuestTable{pack.Id}";
                if (raw.CheckExistDataTableInDB(Database.DB_COMMON, name))
                {
                    var rows = raw.GetTableList<QuestTable1>(Database.DB_COMMON, name);
                    if (rows != null)
                        quests.AddRange(rows.Select(q => new { Pack = pack.Id, q.Id, q.PriorQuestId, q.NextQuestId,
                            q.CharGroupId, q.StoryCharGroupId, q.DeckList, q.ConditionType, q.MagicValue }));
                }
            }
            packs.Add(new { pack.Id, kind = ((Define_PackType)pack.PackType).ToString(), status, error, count = decks.Count - start });
            yield return pack.Id;
        }
        CheckScene();
        WriteTables(raw, null, decks, packs, quests);
    }

    private static string ReadPack(RawDataManager raw, string directory, string current, int id, List<object> decks)
    {
        var option = raw.GetDBName(Database.DB_PACK, id);
        var name = option.ὭὩὭὨὧὪὧὨὮὫὥ;
        if (!File.Exists(Path.Combine(directory, DbFiles.ὢὪὠὪὬὦὨὯὨὤὮ(name)))) return "missing";
        raw.GetSQLite(name, out var existing);
        var state = existing?.ὡὨὩὧὣὠὥὠὯὫὭ ?? ConnectionState.Closed;
        if (state is not (ConnectionState.Open or ConnectionState.Closed))
            throw new InvalidOperationException("已有章节连接未就绪");
        if (state != ConnectionState.Open && name == current) throw new InvalidOperationException("当前章节未连接");
        try
        {
            if (state == ConnectionState.Closed)
            {
                // DB_PACK 在 ServerGameData 模式下同步连接本地文件。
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

    private static void WriteTables(RawDataManager raw, int? pack, List<object> decks, List<object>? packs, List<object>? quests = null)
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
                if (quests != null)
                {
                    Write("quests", quests);
                    Write("members", Rows<CharGroupTable>().Select(c => new { c.Id, c.GroupId, c.CharId, c.Level, c.IsBan }));
                    Write("storyCostumes", Rows<StoryCharGroupTable>().Select(c => new { c.Id, c.GroupId, c.CostumeId }));
                    Write("growth", Rows<CharGrowthTable>().Select(c => new { c.Id, c.CharLevelGroupId, c.MaxLevel }));
                    Write("levels", Rows<CharLevelTable>().Select(c => new { c.GroupId, c.Id, c.Health, c.PhysicalPower, c.MagicPower,
                        c.PhysicalDefense, c.MagicDefense, c.CriticalChance, c.CriticalDamageRate, c.ElementPowerValue, c.ElementDefenseValue }));
                }
                Write("characters", Rows<CharTable>().Select(c => new { c.Id, c.Type, c.UniqueCharId,
                    c.DefaultCostumeId, c.Element, c.UsePackTemporary, c.CharGrowthId,
                    stats = quests != null || c.Type == 5 ? BattleSnapshot.SpawnStats(c) : null }));
                Write("costumes", Rows<CostumeTable>().Select(c => new { c.Id, c.UseUniqueCharId, c.SkillGroupId,
                    immunity = BattleSnapshot.Immunity(c.BuffImmuneGroupID),
                    c.AttackType, c.AttackRange, c.AttackRangeCount, c.TargetType, c.SpAttackAddCount, c.NorSubAttackBuffId }));
                Write("skills", Rows<SkillTable>().Select(s => new { s.GroupId, s.Id, s.SpReqCount, s.Cooldown, s.SkillUseRate,
                    s.AttackType, s.AttackRange, s.AttackRangeCount, s.TargetType, s.MainTargetType, s.MainTargetValue, s.RepeatCount, s.BuffId }));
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

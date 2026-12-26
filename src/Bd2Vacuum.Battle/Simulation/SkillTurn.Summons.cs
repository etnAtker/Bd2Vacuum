namespace Bd2Vacuum.Battle;

internal sealed partial class SkillTurn
{
    // 退场单位不再占格或预约。仍附在其他角色身上的效果继续引用原施法者。
    private Fighter SourceUnit(int id)
    {
        if (units.TryGetValue(id, out var current)) return current;
        foreach (var caster in retired)
            if (caster.Unit.Id == id) return caster.Unit;
        throw new NotSupportedException($"缺少持续效果来源角色 {id}");
    }

    private Skill SourceSkill(int id)
    {
        foreach (var caster in retired)
            if (caster.Unit.Id == id) return caster.Skill;
        foreach (var s in battle.Opposing)
            if (s.Actor == id) return s;
        return battle.FindSkill(id, summons);
    }

    private void Retire(int id)
    {
        buffs.RemoveAll(b => b.Target == id);
        if (buffs.Any(b => b.Source == id))
            retired = [.. retired, new RetiredCaster(units[id] with { Hp = 0 }, SourceSkill(id))];
        EnsureSpawnId();
        units.Remove(id);
        foreach (var key in turns.Keys.Where(k => k.Actor == id).ToArray()) turns.Remove(key);
    }

    private void RemoveSummons(int owner)
    {
        foreach (var pet in summons)
            if (pet.Owner == owner && units.ContainsKey(pet.Skill.Actor)) RemovePet(pet.Skill.Actor);
    }

    private void RemovePet(int id)
    {
        if (pendingPetCosts != null && pendingPetCosts.Remove(id, out int cost)) ChangeSp(true, cost);
        Retire(id);
        team = team.Where(u => u.Id != id).ToArray();
        RefreshAuras();
    }

    private void EnsureSpawnId()
    {
        if (lastSpawnId != 0) return;
        foreach (var u in previous.Units) lastSpawnId = Math.Max(lastSpawnId, u.Id);
        foreach (var source in previous.Retired) lastSpawnId = Math.Max(lastSpawnId, source.Unit.Id);
        foreach (var pet in battle.Pets) lastSpawnId = Math.Max(lastSpawnId, pet.Skill.Actor);
    }

    private int NextSpawnId()
    {
        EnsureSpawnId();
        return ++lastSpawnId;
    }

    private void SpawnEnemies(EnemySpawn template)
    {
        var rules = battle.Rules;
        if (rules.DamageRate is not double damage || rules.HealthRate is not double health)
            throw new NotSupportedException("缺少敌方召唤物的编队倍率");
        // 客户端在编队倍率之后保留两位小数，当前面板的攻魔和生命取整数。
        static double Scale(double value, double factor) => (double)(decimal.Truncate((decimal)(value * factor) * 100) / 100);
        long hp = (long)Scale(template.Unit.MaxHp, health);
        if (hp <= 0) throw new NotSupportedException("敌方召唤物生命倍率无效");
        double physical = Scale(template.Unit.Physical, damage), magic = Scale(template.Unit.Magic, damage);
        int remaining = template.Count;
        for (int cell = 0; cell < rules.Cells && remaining > 0; cell++)
        {
            if (battle.Enemies.Any(u => units.TryGetValue(u.Id, out var other) && other.Cell == cell)) continue;
            int id = NextSpawnId();
            var unit = template.Unit with
            {
                Id = id, Cell = cell, Hp = hp, MaxHp = hp, BasePhysical = physical, BaseMagic = magic,
                Physical = (long)physical, Magic = (long)magic
            };
            var skill = template.Skill with { Actor = id, Basic = template.Skill.Basic! with { Actor = id } };
            units.Add(id, unit);
            spawns = [.. spawns, template with { Count = 1, Unit = unit, Skill = skill }];
            battle = battle with { Enemies = [.. battle.Enemies, unit], Opposing = [.. battle.Opposing, skill] };
            remaining--;
        }
        RefreshAuras();
    }

    private void RemoveEnemy(int id)
    {
        Retire(id);
        actions.Remove(id);
        spawns = spawns.Where(s => s.Unit.Id != id).ToArray();
        battle = battle with
        {
            Enemies = battle.Enemies.Where(u => u.Id != id).ToArray(),
            Opposing = battle.Opposing.Where(s => s.Actor != id).ToArray()
        };
    }

    private void Spawn(Summon pet)
    {
        int cell = 0;
        while (cell < battle.Rules.Cells && (deathCells.Any(z => z.Cell == cell) || battle.Allies.Any(u => units[u.Id].Cell == cell) ||
            team.Any(u => units[u.Id].Cell == cell))) cell++;
        if (cell == battle.Rules.Cells) return;
        // 首只沿用模板编号。同一模板的后续实例独立占格、排队和记录冷却。
        if (summons.Any(p => p.Skill.Actor == pet.Skill.Actor) || previous.Units.Any(u => u.Id == pet.Skill.Actor))
            pet = pet.ForActor(NextSpawnId());
        summons = [.. summons, pet];
        var owner = units[pet.Owner];
        var unit = owner with { Id = pet.Skill.Actor, Cell = cell, Hp = owner.MaxHp, Chain = 0, Element = pet.Element };
        units.Add(unit.Id, unit);
        team = [.. team, unit];
        RefreshAuras();
    }
}

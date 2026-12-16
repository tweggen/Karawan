using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using builtin.tools;
using engine.tale;
using Xunit;

namespace JoyceCode.Tests.engine.tale;


/**
 * KAR-583 - police uniforms are worn by police officers only (owner, 2026-12-16).
 *
 * Drifters and hustlers - the roles that fight back - name no models, so they drew from the
 * default pool, which held both police rigs: a hustler in uniform hit back and then ran, and read
 * as a police officer running away. The default pool now offers no uniform. The draw over it is
 * unchanged, so every NPC that did not draw a uniform keeps its look; one that did gets a model of
 * the same sex, so every NPC keeps its name (the first name follows the sex).
 */
public class NpcUniformTests
{
    /** The pool the default draw was made over before KAR-583, in its order. */
    private static readonly string[] _before =
    {
        "man_business_Rig.fbx", "man_casual_Rig.fbx", "man_coat_winter_Rig.fbx", "man_police_Rig.fbx",
        "man_scientist_Rig.fbx", "woman_actionhero_Rig.fbx", "woman_carpenter_Rig.fbx", "woman_doctor_Rig.fbx",
        "woman_large_Rig.fbx", "woman_mechanic_Rig.fbx", "woman_police_Rig.fbx", "woman_race_car_driver_Rig.fbx"
    };


    [Fact]
    public void TheDefaultPoolHoldsNoUniform()
    {
        Assert.DoesNotContain(NpcLooks.DefaultModels, NpcLooks.IsPoliceUniform);
        Assert.Equal(2, NpcLooks.PoliceModels.Count);
        Assert.All(NpcLooks.PoliceModels, m => Assert.True(NpcLooks.IsPoliceUniform(m)));
    }


    /**
     * Over 20000 NPC keys: no default draw is a uniform; a draw that was not a uniform is the model
     * it always was; one that was keeps its sex, and with it the NPC's name.
     */
    [Fact]
    public void NobodyElseChanges_AndTheUniformedKeepTheirName()
    {
        int uniformed = 0;
        var given = new Dictionary<string, int>();
        for (int i = 0; i < 20000; i++)
        {
            string key = $"cluster-clusters-mydear-{i % 70}-npc-{i}";
            string before = _before[Math.Min((int)(RandomSource.Mixed(key + "-model").GetFloat() * _before.Length), _before.Length - 1)];
            string now = NpcLooks.ModelFile(RandomSource.Mixed(key + "-model"), null);

            Assert.False(NpcLooks.IsPoliceUniform(now), $"{key} wears {now}");
            if (!NpcLooks.IsPoliceUniform(before))
            {
                Assert.Equal(before, now);
                continue;
            }

            ++uniformed;
            given[now] = given.GetValueOrDefault(now) + 1;
            Assert.Equal(NpcLooks.IsMale(before), NpcLooks.IsMale(now));
            Assert.Equal(NpcNames.Of(key, before), NpcNames.Of(key, now));
        }

        // About 2 in 12 drew a uniform; each is spread over the models of its sex, none left out.
        Assert.InRange(uniformed, 2800, 3900);
        Assert.Equal(NpcLooks.DefaultModels.Count, given.Count);
    }


    /**
     * Over the shipped roles: a role that names its models names a uniform only if it is the
     * Police Officer; a role that names none draws from the default pool, which has none.
     */
    [Fact]
    public void OnlyThePoliceOfficerWearsAUniform()
    {
        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../.."));
        var roles = JsonSerializer.Deserialize<List<RoleDefinition>>(
            File.ReadAllText(Path.Combine(root, "models/nogame.roles.json")),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;

        var uniformed = roles.Where(r => r.Models != null && r.Models.Any(NpcLooks.IsPoliceUniform))
            .Select(r => r.Id).ToList();
        Assert.Equal(new[] { "authority" }, uniformed);

        foreach (var role in roles.Where(r => r.Models == null || r.Models.Count == 0))
        {
            for (int i = 0; i < 500; i++)
            {
                string model = NpcLooks.ModelFile(RandomSource.Mixed($"{role.Id}-{i}-model"), role.Models);
                Assert.False(NpcLooks.IsPoliceUniform(model), $"{role.Id} wears {model}");
            }
        }
    }
}

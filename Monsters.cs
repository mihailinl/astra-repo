using System.Collections.Generic;
using Astra.Sdk;
using UnityEngine;

namespace AstraRepo
{
    /// <summary>
    /// The level's monsters that are out and alive, for the foundation's rule of warning
    /// (<see cref="GameIntegration.UseMonsters"/>), and the words her AI is told for them. Read-only, by NAME:
    /// she never touches one, and none of them sees her.
    /// </summary>
    static class Monsters
    {
        static readonly GameType DirectorT = GameType.Find("EnemyDirector");
        static readonly Member<object> Spawned = DirectorT.Member<object>("enemiesSpawned");

        static readonly GameType ParentT = GameType.Find("EnemyParent");
        static readonly Member<object> EnemyOf = ParentT.Member<object>("Enemy");
        static readonly Member<bool> Out = ParentT.Member<bool>("Spawned");
        static readonly Member<string> NameOf = ParentT.Member<string>("enemyName");
        static readonly Member<GameObject> Shown = ParentT.Member<GameObject>("EnableObject");

        static readonly GameType EnemyT = GameType.Find("Enemy");
        static readonly Member<Transform> Centre = EnemyT.Member<Transform>("CenterTransform");
        static readonly Member<bool> HasHealth = EnemyT.Member<bool>("HasHealth");
        static readonly Member<object> Health = EnemyT.Member<object>("Health");

        static readonly GameType HealthT = GameType.Find("EnemyHealth");
        static readonly Member<bool> Dead = HealthT.Member<bool>("dead");

        // An explicit static constructor: these lookups run at first use, after the game has loaded.
        static Monsters() { }

        /// <summary>The game's <c>enemyName</c>, lower case, spaces as underscores: every word but these is
        /// <c>other</c> to the AI (the enum of <c>astra/tools/monsters_nearby.result.json</c> and of
        /// <c>astra/context.json</c>; <c>tools/check-link.py</c> checks it).</summary>
        static readonly HashSet<string> Kinds = new HashSet<string>
        {
            "animal", "apex_predator", "banger", "bella", "birthday_boy", "bowtie", "chef", "cleanup_crew",
            "clown", "elsa", "gambit", "gnome", "headgrab", "headman", "heart_hugger", "huntsman", "loom",
            "mentalist", "oogly", "peeper", "reaper", "robe", "rugrat", "shadow_child", "snatcher", "spewer",
            "tick", "trudge", "upscream", "virus",
        };

        /// <summary>It cannot be seen, only its breath: she knows no more of it than you.</summary>
        const string Unseen = "hidden";

        static readonly HashSet<string> unknown = new HashSet<string>();

        /// <summary>Adds the monsters that are out, alive and can be seen.</summary>
        public static void List(List<Monster> list)
        {
            if (!RepoWorld.InLevel) return;
            foreach (var parent in Repo.Components(Spawned.Get(DirectorT.Static<object>("instance"))))
            {
                if (!Out.Get(parent) || Word(parent) == Unseen) continue;
                var shown = Shown.Get(parent);
                if (shown != null && !shown.activeInHierarchy) continue;
                if (!(EnemyOf.Get(parent) is Component enemy) || enemy == null) continue;
                if (HasHealth.Get(enemy) && Health.Get(enemy) is Component health && health != null && Dead.Get(health)) continue;
                var centre = Centre.Get(enemy);
                list.Add(new Monster(parent, centre != null ? centre.position : enemy.transform.position + Vector3.up));
            }
        }

        static string Word(Component parent) => (NameOf.Get(parent) ?? "").Trim().Replace(' ', '_').ToLowerInvariant();

        /// <summary>What kind it is, as the AI is told.</summary>
        public static string Kind(Component parent)
        {
            string word = Word(parent);
            if (Kinds.Contains(word)) return word;
            if (unknown.Add(word)) Plugin.Log?.LogWarning($"a monster this plugin has no word for: '{word}' (told as 'other')");
            return "other";
        }

        /// <summary>The nearest to <paramref name="from"/> of the monsters she sees, and how many she sees.</summary>
        public static int Nearest(IReadOnlyList<Monster> seen, Vector3 from, out Monster nearest)
        {
            nearest = default;
            int count = 0;
            float best = float.MaxValue;
            foreach (var m in seen)
            {
                if (m.Body == null) continue; // gone since her last look
                count++;
                float d = Vector3.Distance(m.Centre, from);
                if (d >= best) continue;
                best = d;
                nearest = m;
            }
            return count;
        }

        public static void Probe() => List(new List<Monster>());
    }
}

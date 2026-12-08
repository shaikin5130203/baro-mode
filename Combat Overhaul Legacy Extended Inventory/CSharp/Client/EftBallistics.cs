using System;
using System.Collections.Generic;
using System.Reflection;
using Barotrauma;
using Barotrauma.Items.Components;
using Barotrauma.Networking;
using Barotrauma.Particles;
using HarmonyLib;
using Microsoft.Xna.Framework;

namespace ApiMod
{
    public sealed class EftAmmoProfile
    {
        public float FleshDamage;
        public float Bleed;
        public float Penetration;       // 0..100 scale (e.g. 66 for 7N39 Igolnik)
        public float MonsterMultiplier; // 1.0f standard, 1.40..2.20f anti-monster
        public float ArmorWearMult;     // Durability wear multiplier on armor/plates
        public bool IsPellet;
        public bool IsBluntOnly;
    }

    public sealed class EftArmorProfile
    {
        public float BaseThreshold; // Pen threshold (e.g. Class 3=30, 4=40, 5=50, 6=60)
        public float ArmThreshold;  // Optional upper-arm coverage threshold (0 = none unless CoversLimbs)
        public bool CoversHead;
        public bool CoversTorso;
        public bool CoversLimbs;
        public bool IsCarrier;
        public bool IsDegradable;
    }

    [HarmonyPatch]
    static class Patch_Projectile_EftContext
    {
        static IEnumerable<MethodBase> TargetMethods()
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            foreach (MethodInfo m in typeof(Projectile).GetMethods(flags))
            {
                if (m.Name == "HandleProjectileCollision"
                    || m.Name == "Shoot"
                    || m.Name == "Launch"
                    || m.Name == "DoHitscan"
                    || m.Name == "Use")
                {
                    yield return m;
                }
            }
        }

        static void Prefix(Projectile __instance)
        {
            EftBallisticEngine.PushProjectile(__instance?.Item);
        }

        static void Finalizer()
        {
            EftBallisticEngine.PopProjectile();
        }
    }

    [HarmonyPatch(typeof(Character), nameof(Character.DamageLimb))]
    static class Patch_Character_DamageLimb_EftBallistics
    {
        static bool Prefix(
            Character __instance,
            Vector2 worldPosition,
            Limb hitLimb,
            ref IEnumerable<Affliction> afflictions,
            ref float stun,
            Vector2 attackImpulse,
            Character attacker,
            ref float damageMultiplier,
            ref float penetration)
        {
            return EftBallisticEngine.ProcessLimbHit(
                __instance,
                worldPosition,
                hitLimb,
                ref afflictions,
                ref stun,
                attackImpulse,
                attacker,
                ref damageMultiplier,
                ref penetration);
        }
    }

    [HarmonyPatch(typeof(GameClient), "ReadDataMessage", new Type[] { typeof(IReadMessage) })]
    static class Patch_GameClient_EftImpactSync
    {
        static bool Prefix(IReadMessage inc)
        {
            if (inc == null) { return true; }
            int savedBitPos = inc.BitPosition;
            try
            {
                if (inc.BitPosition + 24 > inc.LengthBits)
                {
                    return true;
                }
                byte header = inc.ReadByte();
                if (header != EftBallisticEngine.ImpactPacketHeader)
                {
                    inc.BitPosition = savedBitPos;
                    return true;
                }
                byte m1 = inc.ReadByte();
                byte m2 = inc.ReadByte();
                if (m1 != EftBallisticEngine.ImpactMagic1 || m2 != EftBallisticEngine.ImpactMagic2)
                {
                    inc.BitPosition = savedBitPos;
                    return true;
                }

                ushort targetId = inc.ReadUInt16();
                float hx = inc.ReadSingle();
                float hy = inc.ReadSingle();
                float dx = inc.ReadSingle();
                float dy = inc.ReadSingle();
                byte surfaceKind = inc.ReadByte();
                bool penetrated = inc.ReadBoolean();
                bool isTorsoSize = inc.ReadBoolean();

                EftBallisticEngine.SpawnNetworkImpactEffects(
                    targetId,
                    new Vector2(hx, hy),
                    new Vector2(dx, dy),
                    surfaceKind,
                    penetrated,
                    isTorsoSize);
                return false;
            }
            catch
            {
                try { inc.BitPosition = savedBitPos; } catch { }
                return true;
            }
        }
    }

    static class EftBallisticEngine
    {
        [ThreadStatic]
        private static Stack<string> projectileStack;

        private static readonly Random Rng = new Random();

        public const byte ImpactPacketHeader = 247;
        public const byte ImpactMagic1 = 0xEF;
        public const byte ImpactMagic2 = 0x7A;

        public static string NormalizeItemId(string id)
        {
            if (string.IsNullOrEmpty(id)) { return id; }
            const string suffix = "_noninteractable";
            if (id.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                return id.Substring(0, id.Length - suffix.Length);
            }
            return id;
        }

        public static void PushProjectile(Item projectileItem)
        {
            if (projectileStack == null) { projectileStack = new Stack<string>(4); }
            string id = NormalizeItemId(projectileItem?.Prefab?.Identifier.Value ?? string.Empty);
            projectileStack.Push(id);
        }

        public static void PopProjectile()
        {
            if (projectileStack != null && projectileStack.Count > 0)
            {
                projectileStack.Pop();
            }
        }

        private static string CurrentProjectileId(Character attacker, IEnumerable<Affliction> afflictions)
        {
            if (projectileStack != null && projectileStack.Count > 0)
            {
                string id = NormalizeItemId(projectileStack.Peek());
                if (!string.IsNullOrEmpty(id) && AmmoMap.ContainsKey(id))
                {
                    return id;
                }
            }

            if (attacker != null && !attacker.Removed)
            {
                foreach (Item held in attacker.HeldItems)
                {
                    if (held == null || held.Removed) { continue; }
                    string heldId = NormalizeItemId(held.Prefab?.Identifier.Value);
                    if (!string.IsNullOrEmpty(heldId) && AmmoMap.ContainsKey(heldId))
                    {
                        return heldId;
                    }
                    if (held.OwnInventory != null)
                    {
                        for (int i = 0; i < held.OwnInventory.Capacity; i++)
                        {
                            Item contained = ApiHelpers.SafeGetItemAt(held.OwnInventory, i);
                            if (contained != null)
                            {
                                string contId = NormalizeItemId(contained.Prefab?.Identifier.Value);
                                if (!string.IsNullOrEmpty(contId) && AmmoMap.ContainsKey(contId))
                                {
                                    return contId;
                                }
                                if (contained.OwnInventory != null)
                                {
                                    for (int j = 0; j < contained.OwnInventory.Capacity; j++)
                                    {
                                        Item subCont = ApiHelpers.SafeGetItemAt(contained.OwnInventory, j);
                                        if (subCont != null)
                                        {
                                            string subId = NormalizeItemId(subCont.Prefab?.Identifier.Value);
                                            if (!string.IsNullOrEmpty(subId) && AmmoMap.ContainsKey(subId))
                                            {
                                                return subId;
                                            }
                                        }
                                    }
                                }
                            }
                        }
                    }
                    if (!string.IsNullOrEmpty(heldId))
                    {
                        string mappedAmmo = WeaponToDefaultAmmo(heldId);
                        if (!string.IsNullOrEmpty(mappedAmmo))
                        {
                            return mappedAmmo;
                        }
                    }
                }
            }

            return "5.45mm_round";
        }

        private static string WeaponToDefaultAmmo(string weaponId)
        {
            if (string.IsNullOrEmpty(weaponId)) { return null; }
            string lower = NormalizeItemId(weaponId).ToLowerInvariant();
            if (lower.Contains("machinegun_air")) { return "co_airgunround"; }
            if (lower.Contains("shotgun_air")) { return "shotgunshellblunt"; }
            if (lower.Contains("concussion_carbine")) { return "concussion_round"; }
            if (lower.Contains("nucleargun")) { return "nucleargun_round"; }
            if (lower.Contains("shotgun") || lower.Contains("autoshotgun") || lower.Contains("atas12") || lower.Contains("atcs12") || lower.Contains("pipegun12"))
            {
                return "shotgunshell";
            }
            if (lower.Contains("groza") || lower.Contains("545") || lower.Contains("5.45"))
            {
                return "5.45mm_round";
            }
            if (lower.Contains("556") || lower.Contains("5.56") || lower.Contains("carbine_medic"))
            {
                return "5.56mm_round";
            }
            if (lower.Contains("9x39") || lower.Contains("939") || lower.Contains("assaultrifle"))
            {
                return "9x39mm_round";
            }
            if (lower.Contains("57") || lower.Contains("5.7"))
            {
                return "5.7mm_round";
            }
            if (lower.Contains("45"))
            {
                return "45_round";
            }
            if (lower.Contains("44") || lower.Contains("magnum") || lower.Contains("anaconda") || lower.Contains("rsh12"))
            {
                return "44_round";
            }
            if (lower.Contains("38"))
            {
                return "38_round";
            }
            if (lower.Contains("762pipegun") || lower.Contains("pkp") || lower.Contains("hmg") || lower.Contains("lmg"))
            {
                return "mg_round";
            }
            if (lower.Contains("762") || lower.Contains("7.62") || lower.Contains("handcannon") || lower.Contains("rifle") || lower.Contains("sniper") || lower.Contains("g3") || lower.Contains("m107") || lower.Contains("scar"))
            {
                return "7.62mm_round";
            }
            if (lower.Contains("revolver"))
            {
                return "38_round";
            }
            if (lower.Contains("9mm") || lower.Contains("919") || lower.Contains("9_smg") || lower.Contains("9pipegun") || lower.Contains("smg") || lower.Contains("uzi") || lower.Contains("vector") || lower.Contains("sr2") || lower.Contains("machinepistol") || lower.Contains("pistol") || lower.Contains("deagle") || lower.Contains("leon"))
            {
                return "9mm_round";
            }
            if (lower.Contains("mg") || lower.Contains("ak") || lower.Contains("m4") || lower.Contains("assault"))
            {
                return "5.45mm_round";
            }
            return "5.45mm_round";
        }

        private static readonly Dictionary<string, EftAmmoProfile> AmmoMap = new Dictionary<string, EftAmmoProfile>(StringComparer.OrdinalIgnoreCase)
        {
            // 5.45x39
            { "5.45mm_round_hp",         new EftAmmoProfile { FleshDamage = 58f, Bleed = 35f, Penetration = 11f, MonsterMultiplier = 1.05f, ArmorWearMult = 0.70f } },
            { "5.45mm_round_prs",        new EftAmmoProfile { FleshDamage = 52f, Bleed = 28f, Penetration = 14f, MonsterMultiplier = 1.00f, ArmorWearMult = 0.75f } },
            { "5.45mm_round_sb",         new EftAmmoProfile { FleshDamage = 54f, Bleed = 24f, Penetration = 17f, MonsterMultiplier = 1.00f, ArmorWearMult = 0.80f } },
            { "5.45mm_round_t",          new EftAmmoProfile { FleshDamage = 46f, Bleed = 24f, Penetration = 20f, MonsterMultiplier = 1.00f, ArmorWearMult = 0.85f } },
            { "5.45mm_round_fmj",        new EftAmmoProfile { FleshDamage = 44f, Bleed = 24f, Penetration = 24f, MonsterMultiplier = 1.00f, ArmorWearMult = 0.90f } },
            { "5.45mm_round",            new EftAmmoProfile { FleshDamage = 41f, Bleed = 25f, Penetration = 28f, MonsterMultiplier = 1.00f, ArmorWearMult = 1.00f } },
            { "5.45mm_round_pp",         new EftAmmoProfile { FleshDamage = 39f, Bleed = 25f, Penetration = 36f, MonsterMultiplier = 1.00f, ArmorWearMult = 1.15f } },
            { "5.45mm_round_bp",         new EftAmmoProfile { FleshDamage = 37f, Bleed = 24f, Penetration = 45f, MonsterMultiplier = 1.00f, ArmorWearMult = 1.25f } },
            { "5.45mm_round_bs",         new EftAmmoProfile { FleshDamage = 34f, Bleed = 22f, Penetration = 51f, MonsterMultiplier = 1.00f, ArmorWearMult = 1.35f } },
            { "5.45mm_round_igolnik",    new EftAmmoProfile { FleshDamage = 31f, Bleed = 20f, Penetration = 66f, MonsterMultiplier = 1.00f, ArmorWearMult = 1.50f } },
            { "5.45mm_round_incendiary", new EftAmmoProfile { FleshDamage = 32f, Bleed = 12f, Penetration = 10f, MonsterMultiplier = 1.85f, ArmorWearMult = 0.65f } },
            { "5.45mm_round_acid",       new EftAmmoProfile { FleshDamage = 32f, Bleed = 14f, Penetration = 9f,  MonsterMultiplier = 1.80f, ArmorWearMult = 0.65f } },

            // 5.56x45
            { "5.56mm_round_hp",         new EftAmmoProfile { FleshDamage = 62f, Bleed = 40f, Penetration = 14f, MonsterMultiplier = 1.05f, ArmorWearMult = 0.75f } },
            { "5.56mm_round_mk255",      new EftAmmoProfile { FleshDamage = 52f, Bleed = 30f, Penetration = 21f, MonsterMultiplier = 1.00f, ArmorWearMult = 0.85f } },
            { "5.56mm_round_fmj",        new EftAmmoProfile { FleshDamage = 47f, Bleed = 26f, Penetration = 24f, MonsterMultiplier = 1.00f, ArmorWearMult = 0.90f } },
            { "5.56mm_round",            new EftAmmoProfile { FleshDamage = 43f, Bleed = 26f, Penetration = 31f, MonsterMultiplier = 1.00f, ArmorWearMult = 1.05f } },
            { "5.56mm_round_m856a1",     new EftAmmoProfile { FleshDamage = 41f, Bleed = 25f, Penetration = 34f, MonsterMultiplier = 1.00f, ArmorWearMult = 1.10f } },
            { "5.56mm_round_m855a1",     new EftAmmoProfile { FleshDamage = 39f, Bleed = 25f, Penetration = 44f, MonsterMultiplier = 1.00f, ArmorWearMult = 1.25f } },
            { "5.56mm_round_m995",       new EftAmmoProfile { FleshDamage = 35f, Bleed = 22f, Penetration = 53f, MonsterMultiplier = 1.00f, ArmorWearMult = 1.35f } },
            { "5.56mm_round_ssa_ap",     new EftAmmoProfile { FleshDamage = 33f, Bleed = 20f, Penetration = 60f, MonsterMultiplier = 1.00f, ArmorWearMult = 1.45f } },
            { "5.56mm_round_acid",       new EftAmmoProfile { FleshDamage = 34f, Bleed = 15f, Penetration = 9f,  MonsterMultiplier = 1.85f, ArmorWearMult = 0.65f } },
            { "5.56mm_round_raptorbane", new EftAmmoProfile { FleshDamage = 46f, Bleed = 42f, Penetration = 11f, MonsterMultiplier = 2.15f, ArmorWearMult = 0.70f } },

            // 7.62x51
            { "7.62mm_round_ultranossler", new EftAmmoProfile { FleshDamage = 94f, Bleed = 48f, Penetration = 16f, MonsterMultiplier = 1.10f, ArmorWearMult = 0.95f } },
            { "7.62mm_round_light",        new EftAmmoProfile { FleshDamage = 74f, Bleed = 34f, Penetration = 37f, MonsterMultiplier = 1.00f, ArmorWearMult = 1.20f } },
            { "7.62mm_round",              new EftAmmoProfile { FleshDamage = 68f, Bleed = 34f, Penetration = 43f, MonsterMultiplier = 1.00f, ArmorWearMult = 1.35f } },
            { "7.62mm_round_m62",          new EftAmmoProfile { FleshDamage = 65f, Bleed = 32f, Penetration = 47f, MonsterMultiplier = 1.00f, ArmorWearMult = 1.45f } },
            { "7.62mm_round_m61",          new EftAmmoProfile { FleshDamage = 58f, Bleed = 30f, Penetration = 61f, MonsterMultiplier = 1.00f, ArmorWearMult = 1.65f } },
            { "7.62mm_round_m993",         new EftAmmoProfile { FleshDamage = 54f, Bleed = 28f, Penetration = 70f, MonsterMultiplier = 1.00f, ArmorWearMult = 1.80f } },
            { "7.62mm_round_incendiary",   new EftAmmoProfile { FleshDamage = 60f, Bleed = 20f, Penetration = 12f, MonsterMultiplier = 1.95f, ArmorWearMult = 0.75f } },
            { "7.62mm_round_acid",         new EftAmmoProfile { FleshDamage = 60f, Bleed = 22f, Penetration = 11f, MonsterMultiplier = 1.95f, ArmorWearMult = 0.75f } },
            { "riflebullet",               new EftAmmoProfile { FleshDamage = 68f, Bleed = 34f, Penetration = 43f, MonsterMultiplier = 1.00f, ArmorWearMult = 1.35f } },
            { "handcannonround",           new EftAmmoProfile { FleshDamage = 68f, Bleed = 34f, Penetration = 43f, MonsterMultiplier = 1.00f, ArmorWearMult = 1.35f } },

            // 9x39
            { "9x39mm_round_fmj",    new EftAmmoProfile { FleshDamage = 66f, Bleed = 34f, Penetration = 22f, MonsterMultiplier = 1.00f, ArmorWearMult = 0.95f } },
            { "9x39mm_round_hs",     new EftAmmoProfile { FleshDamage = 62f, Bleed = 30f, Penetration = 28f, MonsterMultiplier = 1.00f, ArmorWearMult = 1.05f } },
            { "9x39mm_round",        new EftAmmoProfile { FleshDamage = 58f, Bleed = 30f, Penetration = 35f, MonsterMultiplier = 1.00f, ArmorWearMult = 1.15f } },
            { "9x39mm_round_pab9",   new EftAmmoProfile { FleshDamage = 54f, Bleed = 28f, Penetration = 43f, MonsterMultiplier = 1.00f, ArmorWearMult = 1.30f } },
            { "9x39mm_round_sp6",    new EftAmmoProfile { FleshDamage = 51f, Bleed = 28f, Penetration = 48f, MonsterMultiplier = 1.00f, ArmorWearMult = 1.40f } },
            { "9x39mm_round_bp",     new EftAmmoProfile { FleshDamage = 48f, Bleed = 26f, Penetration = 55f, MonsterMultiplier = 1.00f, ArmorWearMult = 1.50f } },
            { "9x39mm_round_acid",   new EftAmmoProfile { FleshDamage = 48f, Bleed = 20f, Penetration = 10f, MonsterMultiplier = 1.90f, ArmorWearMult = 0.70f } },
            { "9x39mm_round_barbed", new EftAmmoProfile { FleshDamage = 60f, Bleed = 45f, Penetration = 12f, MonsterMultiplier = 2.20f, ArmorWearMult = 0.75f } },

            // 7.62x39 (mg_round)
            { "mg_round_hp",          new EftAmmoProfile { FleshDamage = 58f, Bleed = 36f, Penetration = 15f, MonsterMultiplier = 1.05f, ArmorWearMult = 0.80f } },
            { "mg_round",             new EftAmmoProfile { FleshDamage = 41f, Bleed = 24f, Penetration = 34f, MonsterMultiplier = 1.00f, ArmorWearMult = 1.10f } },
            { "mg_round_pp",          new EftAmmoProfile { FleshDamage = 39f, Bleed = 24f, Penetration = 41f, MonsterMultiplier = 1.00f, ArmorWearMult = 1.25f } },
            { "mg_round_bp",          new EftAmmoProfile { FleshDamage = 37f, Bleed = 24f, Penetration = 47f, MonsterMultiplier = 1.00f, ArmorWearMult = 1.35f } },
            { "mg_round_mai_ap",      new EftAmmoProfile { FleshDamage = 34f, Bleed = 20f, Penetration = 58f, MonsterMultiplier = 1.00f, ArmorWearMult = 1.50f } },
            { "mg_round_thermobaric", new EftAmmoProfile { FleshDamage = 35f, Bleed = 12f, Penetration = 10f, MonsterMultiplier = 2.00f, ArmorWearMult = 0.70f } },
            { "mg_round_acid",        new EftAmmoProfile { FleshDamage = 35f, Bleed = 14f, Penetration = 9f,  MonsterMultiplier = 1.85f, ArmorWearMult = 0.70f } },

            // 5.7x28
            { "5.7mm_round_hp",    new EftAmmoProfile { FleshDamage = 52f, Bleed = 34f, Penetration = 10f, MonsterMultiplier = 1.05f, ArmorWearMult = 0.65f } },
            { "5.7mm_round_lb",    new EftAmmoProfile { FleshDamage = 44f, Bleed = 24f, Penetration = 22f, MonsterMultiplier = 1.00f, ArmorWearMult = 0.85f } },
            { "5.7mm_round",       new EftAmmoProfile { FleshDamage = 38f, Bleed = 20f, Penetration = 33f, MonsterMultiplier = 1.00f, ArmorWearMult = 1.00f } },
            { "5.7mm_round_ss190", new EftAmmoProfile { FleshDamage = 35f, Bleed = 20f, Penetration = 40f, MonsterMultiplier = 1.00f, ArmorWearMult = 1.15f } },
            { "5.7mm_round_acid",  new EftAmmoProfile { FleshDamage = 34f, Bleed = 14f, Penetration = 8f,  MonsterMultiplier = 1.85f, ArmorWearMult = 0.60f } },

            // 9x19
            { "9mm_round_quakemaker", new EftAmmoProfile { FleshDamage = 58f, Bleed = 34f, Penetration = 8f,  MonsterMultiplier = 1.05f, ArmorWearMult = 0.60f } },
            { "9mm_round_luger",      new EftAmmoProfile { FleshDamage = 51f, Bleed = 28f, Penetration = 12f, MonsterMultiplier = 1.00f, ArmorWearMult = 0.70f } },
            { "9mm_round_pso",        new EftAmmoProfile { FleshDamage = 46f, Bleed = 24f, Penetration = 10f, MonsterMultiplier = 1.00f, ArmorWearMult = 0.65f } },
            { "9mm_round",            new EftAmmoProfile { FleshDamage = 38f, Bleed = 20f, Penetration = 20f, MonsterMultiplier = 1.00f, ArmorWearMult = 0.80f } },
            { "9mm_round_ap",         new EftAmmoProfile { FleshDamage = 35f, Bleed = 20f, Penetration = 30f, MonsterMultiplier = 1.00f, ArmorWearMult = 0.95f } },
            { "9mm_round_pbp",        new EftAmmoProfile { FleshDamage = 32f, Bleed = 18f, Penetration = 38f, MonsterMultiplier = 1.00f, ArmorWearMult = 1.10f } },
            { "9mm_round_hs",         new EftAmmoProfile { FleshDamage = 32f, Bleed = 10f, Penetration = 7f,  MonsterMultiplier = 1.85f, ArmorWearMult = 0.55f } },
            { "9mm_round_acid",       new EftAmmoProfile { FleshDamage = 32f, Bleed = 12f, Penetration = 7f,  MonsterMultiplier = 1.80f, ArmorWearMult = 0.55f } },

            // .45 ACP
            { "45_round_rip",        new EftAmmoProfile { FleshDamage = 82f, Bleed = 45f, Penetration = 4f,  MonsterMultiplier = 1.10f, ArmorWearMult = 0.60f } },
            { "45_round_hydrashock", new EftAmmoProfile { FleshDamage = 66f, Bleed = 34f, Penetration = 14f, MonsterMultiplier = 1.05f, ArmorWearMult = 0.75f } },
            { "45_round",            new EftAmmoProfile { FleshDamage = 50f, Bleed = 24f, Penetration = 24f, MonsterMultiplier = 1.00f, ArmorWearMult = 0.90f } },
            { "45_round_ap",         new EftAmmoProfile { FleshDamage = 44f, Bleed = 22f, Penetration = 38f, MonsterMultiplier = 1.00f, ArmorWearMult = 1.15f } },
            { "45_round_acid",       new EftAmmoProfile { FleshDamage = 45f, Bleed = 16f, Penetration = 8f,  MonsterMultiplier = 1.85f, ArmorWearMult = 0.60f } },

            // .44 Magnum
            { "44_round_sg",   new EftAmmoProfile { FleshDamage = 14f, Bleed = 6f,  Penetration = 6f,  MonsterMultiplier = 1.00f, ArmorWearMult = 0.35f, IsPellet = true } },
            { "44_round",      new EftAmmoProfile { FleshDamage = 76f, Bleed = 30f, Penetration = 26f, MonsterMultiplier = 1.00f, ArmorWearMult = 1.05f } },
            { "44_round_fmj",  new EftAmmoProfile { FleshDamage = 68f, Bleed = 26f, Penetration = 36f, MonsterMultiplier = 1.00f, ArmorWearMult = 1.20f } },
            { "44_round_ap",   new EftAmmoProfile { FleshDamage = 60f, Bleed = 24f, Penetration = 48f, MonsterMultiplier = 1.00f, ArmorWearMult = 1.40f } },
            { "44_round_acid", new EftAmmoProfile { FleshDamage = 62f, Bleed = 18f, Penetration = 10f, MonsterMultiplier = 1.90f, ArmorWearMult = 0.70f } },

            // .38 Special
            { "38_round_jhp",             new EftAmmoProfile { FleshDamage = 68f, Bleed = 34f, Penetration = 14f, MonsterMultiplier = 1.05f, ArmorWearMult = 0.75f } },
            { "38_round",                 new EftAmmoProfile { FleshDamage = 58f, Bleed = 28f, Penetration = 18f, MonsterMultiplier = 1.00f, ArmorWearMult = 0.80f } },
            { "38_round_ap",              new EftAmmoProfile { FleshDamage = 52f, Bleed = 24f, Penetration = 36f, MonsterMultiplier = 1.00f, ArmorWearMult = 1.15f } },
            { "38_round_acid",            new EftAmmoProfile { FleshDamage = 50f, Bleed = 18f, Penetration = 8f,  MonsterMultiplier = 1.85f, ArmorWearMult = 0.60f } },
            { "revolverround",            new EftAmmoProfile { FleshDamage = 58f, Bleed = 28f, Penetration = 18f, MonsterMultiplier = 1.00f, ArmorWearMult = 0.80f } },
            { "revolverrounddepletedfuel",new EftAmmoProfile { FleshDamage = 52f, Bleed = 24f, Penetration = 36f, MonsterMultiplier = 1.00f, ArmorWearMult = 1.15f } },

            // 12 Gauge
            { "shotgunshell",              new EftAmmoProfile { FleshDamage = 10f, Bleed = 4f,  Penetration = 6f,  MonsterMultiplier = 1.00f, ArmorWearMult = 0.30f, IsPellet = true } },
            { "shotgunshell_magnum",       new EftAmmoProfile { FleshDamage = 13f, Bleed = 5f,  Penetration = 8f,  MonsterMultiplier = 1.05f, ArmorWearMult = 0.38f, IsPellet = true } },
            { "shotgunshellblunt",         new EftAmmoProfile { FleshDamage = 6f,  Bleed = 0f,  Penetration = 4f,  MonsterMultiplier = 1.00f, ArmorWearMult = 0.25f, IsPellet = true, IsBluntOnly = true } },
            { "shotgundart",               new EftAmmoProfile { FleshDamage = 20f, Bleed = 8f,  Penetration = 33f, MonsterMultiplier = 1.00f, ArmorWearMult = 0.75f, IsPellet = true } },
            { "co_shotgunslug",            new EftAmmoProfile { FleshDamage = 95f, Bleed = 35f, Penetration = 40f, MonsterMultiplier = 1.00f, ArmorWearMult = 1.65f } },
            { "shotgunslug_piranha",       new EftAmmoProfile { FleshDamage = 24f, Bleed = 12f, Penetration = 25f, MonsterMultiplier = 1.40f, ArmorWearMult = 0.70f, IsPellet = true } },
            { "shotgunslug_dragonsbreath", new EftAmmoProfile { FleshDamage = 13f, Bleed = 4f,  Penetration = 6f,  MonsterMultiplier = 1.60f, ArmorWearMult = 0.35f, IsPellet = true } },
            { "co_shotgunslug_acid",       new EftAmmoProfile { FleshDamage = 70f, Bleed = 18f, Penetration = 12f, MonsterMultiplier = 2.00f, ArmorWearMult = 0.80f } },
            { "shotgunslugfixfoam",        new EftAmmoProfile { FleshDamage = 20f, Bleed = 2f,  Penetration = 8f,  MonsterMultiplier = 1.00f, ArmorWearMult = 0.50f } },
            { "shotgunslugexplosive",      new EftAmmoProfile { FleshDamage = 45f, Bleed = 10f, Penetration = 20f, MonsterMultiplier = 1.15f, ArmorWearMult = 1.10f } },

            // Airgun / Special COL rounds
            { "co_airgunround",            new EftAmmoProfile { FleshDamage = 27.5f, Bleed = 7f,  Penetration = 12f, MonsterMultiplier = 1.00f, ArmorWearMult = 0.70f } },
            { "co_airgunround_improved",   new EftAmmoProfile { FleshDamage = 35f,   Bleed = 12f, Penetration = 20f, MonsterMultiplier = 1.00f, ArmorWearMult = 0.85f } },
            { "co_airgunround_physicorium",new EftAmmoProfile { FleshDamage = 42f,   Bleed = 25f, Penetration = 48f, MonsterMultiplier = 1.00f, ArmorWearMult = 1.30f } },
            { "co_airgunround_incendiary", new EftAmmoProfile { FleshDamage = 25.5f, Bleed = 2f,  Penetration = 10f, MonsterMultiplier = 1.80f, ArmorWearMult = 0.65f } },
            { "concussion_round",          new EftAmmoProfile { FleshDamage = 5f,    Bleed = 2f,  Penetration = 6f,  MonsterMultiplier = 1.00f, ArmorWearMult = 0.35f } },
            { "nucleargun_round",          new EftAmmoProfile { FleshDamage = 120f,  Bleed = 45f, Penetration = 68f, MonsterMultiplier = 1.15f, ArmorWearMult = 1.80f } },
            { "co_grapeshot_pellet",       new EftAmmoProfile { FleshDamage = 45f,   Bleed = 30f, Penetration = 25f, MonsterMultiplier = 1.00f, ArmorWearMult = 0.90f, IsPellet = true } },
            { "sturmfaustrocket_grapeshot",new EftAmmoProfile { FleshDamage = 400f,  Bleed = 20f, Penetration = 60f, MonsterMultiplier = 1.25f, ArmorWearMult = 2.00f } },
            { "chaingunboltdmind",         new EftAmmoProfile { FleshDamage = 14f,   Bleed = 3f,  Penetration = 35f, MonsterMultiplier = 1.00f, ArmorWearMult = 1.00f } },
            { "coiprojectile",             new EftAmmoProfile { FleshDamage = 90f,   Bleed = 70f, Penetration = 62f, MonsterMultiplier = 1.10f, ArmorWearMult = 1.65f } },
        };

        private static readonly Dictionary<string, float> PlateThresholdMap = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase)
        {
            { "eft_plate_3_steel",      34f },
            { "eft_plate_4_ceramic",    44f },
            { "eft_plate_4_titanium",   46f },
            { "eft_plate_5_uhmwpe",     54f },
            { "eft_plate_6_coalition",  64f },
            { "eft_plate_6_separatist", 64f },
        };

        private static readonly Dictionary<string, EftArmorProfile> ArmorMap = new Dictionary<string, EftArmorProfile>(StringComparer.OrdinalIgnoreCase)
        {
            // Plate carriers & armored rigs (soft backing class + contained plate)
            { "eft_pc_slick",      new EftArmorProfile { BaseThreshold = 0f,  CoversTorso = true, IsCarrier = true } },
            { "eft_pc_coalition",  new EftArmorProfile { BaseThreshold = 16f, ArmThreshold = 12f, CoversTorso = true, IsCarrier = true } },
            { "eft_pc_separatist", new EftArmorProfile { BaseThreshold = 16f, ArmThreshold = 12f, CoversTorso = true, IsCarrier = true } },
            { "eft_pc_juggernaut", new EftArmorProfile { BaseThreshold = 24f, CoversTorso = true, CoversLimbs = true, IsCarrier = true } },
            { "eft_rig_scout",     new EftArmorProfile { BaseThreshold = 0f,  CoversTorso = true, IsCarrier = true } },
            { "eft_rig_bastion",   new EftArmorProfile { BaseThreshold = 16f, ArmThreshold = 12f, CoversTorso = true, IsCarrier = true } },
            { "eft_rig_vanguard",  new EftArmorProfile { BaseThreshold = 16f, ArmThreshold = 12f, CoversTorso = true, IsCarrier = true } },
            { "eft_rig_aegis",     new EftArmorProfile { BaseThreshold = 24f, CoversTorso = true, CoversLimbs = true, IsCarrier = true } },

            // Soft & Heavy Vests (Class 2 - Class 5, degradable -> repaired once at -1 class)
            { "makeshiftarmor",                        new EftArmorProfile { BaseThreshold = 20f, CoversTorso = true, IsDegradable = true } },
            { "makeshiftarmor_repaired",               new EftArmorProfile { BaseThreshold = 10f, CoversTorso = true, IsDegradable = true } },
            { "co_bodyarmor_improvised",               new EftArmorProfile { BaseThreshold = 20f, CoversTorso = true, IsDegradable = true } },
            { "co_bodyarmor_improvised_repaired",      new EftArmorProfile { BaseThreshold = 10f, CoversTorso = true, IsDegradable = true } },
            { "flaksuit",                              new EftArmorProfile { BaseThreshold = 22f, ArmThreshold = 14f, CoversTorso = true, IsDegradable = true } },
            { "flaksuit_repaired",                     new EftArmorProfile { BaseThreshold = 12f, ArmThreshold = 8f,  CoversTorso = true, IsDegradable = true } },
            { "bodyarmor",                             new EftArmorProfile { BaseThreshold = 30f, ArmThreshold = 18f, CoversTorso = true, IsDegradable = true } },
            { "bodyarmor_repaired",                    new EftArmorProfile { BaseThreshold = 20f, ArmThreshold = 12f, CoversTorso = true, IsDegradable = true } },
            { "bodyarmor_upgrade_inventory",           new EftArmorProfile { BaseThreshold = 30f, ArmThreshold = 18f, CoversTorso = true, IsDegradable = true } },
            { "bodyarmor_upgrade_inventory_repaired",  new EftArmorProfile { BaseThreshold = 20f, ArmThreshold = 12f, CoversTorso = true, IsDegradable = true } },
            { "bodyarmor_upgrade_toughness",           new EftArmorProfile { BaseThreshold = 38f, ArmThreshold = 22f, CoversTorso = true, IsDegradable = true } },
            { "bodyarmor_upgrade_toughness_repaired",  new EftArmorProfile { BaseThreshold = 28f, ArmThreshold = 16f, CoversTorso = true, IsDegradable = true } },
            { "piratebodyarmor",                       new EftArmorProfile { BaseThreshold = 30f, ArmThreshold = 18f, CoversTorso = true, IsDegradable = true } },
            { "piratebodyarmor_repaired",              new EftArmorProfile { BaseThreshold = 20f, ArmThreshold = 12f, CoversTorso = true, IsDegradable = true } },
            { "piratebodyarmor_upgrade_inventory",     new EftArmorProfile { BaseThreshold = 30f, ArmThreshold = 18f, CoversTorso = true, IsDegradable = true } },
            { "piratebodyarmor_upgrade_inventory_repaired", new EftArmorProfile { BaseThreshold = 20f, ArmThreshold = 12f, CoversTorso = true, IsDegradable = true } },
            { "co_bodyarmor_alt",                      new EftArmorProfile { BaseThreshold = 32f, ArmThreshold = 20f, CoversTorso = true, IsDegradable = true } },
            { "co_bodyarmor_alt_repaired",             new EftArmorProfile { BaseThreshold = 22f, ArmThreshold = 14f, CoversTorso = true, IsDegradable = true } },
            { "tacticalbodyarmor",                     new EftArmorProfile { BaseThreshold = 34f, ArmThreshold = 18f, CoversTorso = true, IsDegradable = true } },
            { "bodyarmor_m",                           new EftArmorProfile { BaseThreshold = 40f, ArmThreshold = 24f, CoversTorso = true, IsDegradable = true } },
            { "bodyarmor_m_repaired",                  new EftArmorProfile { BaseThreshold = 30f, ArmThreshold = 18f, CoversTorso = true, IsDegradable = true } },
            { "bodyarmor_m_upgrade_coverage",          new EftArmorProfile { BaseThreshold = 42f, CoversTorso = true, CoversLimbs = true, IsDegradable = true } },
            { "bodyarmor_m_upgrade_coverage_repaired", new EftArmorProfile { BaseThreshold = 32f, CoversTorso = true, CoversLimbs = true, IsDegradable = true } },
            { "bodyarmor_m_upgrade_smallitem",         new EftArmorProfile { BaseThreshold = 40f, ArmThreshold = 24f, CoversTorso = true, IsDegradable = true } },
            { "bodyarmor_m_upgrade_smallitem_repaired",new EftArmorProfile { BaseThreshold = 30f, ArmThreshold = 18f, CoversTorso = true, IsDegradable = true } },
            { "co_riotarmor_lightweight",              new EftArmorProfile { BaseThreshold = 42f, CoversTorso = true, CoversLimbs = true, IsDegradable = true } },
            { "co_riotarmor_lightweight_repaired",     new EftArmorProfile { BaseThreshold = 32f, CoversTorso = true, CoversLimbs = true, IsDegradable = true } },
            { "co_riotarmor",                          new EftArmorProfile { BaseThreshold = 50f, CoversTorso = true, CoversLimbs = true, IsDegradable = true } },
            { "co_riotarmor_repaired",                 new EftArmorProfile { BaseThreshold = 40f, CoversTorso = true, CoversLimbs = true, IsDegradable = true } },
            { "co_riotarmor_upgrade_injector",         new EftArmorProfile { BaseThreshold = 50f, CoversTorso = true, CoversLimbs = true, IsDegradable = true } },
            { "co_riotarmor_upgrade_injector_repaired",new EftArmorProfile { BaseThreshold = 40f, CoversTorso = true, CoversLimbs = true, IsDegradable = true } },
            { "separatistbodyarmor_heavy",             new EftArmorProfile { BaseThreshold = 52f, CoversTorso = true, CoversLimbs = true, IsDegradable = true } },
            { "separatistbodyarmor_heavy_repaired",    new EftArmorProfile { BaseThreshold = 42f, CoversTorso = true, CoversLimbs = true, IsDegradable = true } },

            // Helmets (Class 1 - Class 5)
            { "ballistichelmet_bandit",                    new EftArmorProfile { BaseThreshold = 16f, CoversHead = true } },
            { "ballistichelmet_bandit_alt3",               new EftArmorProfile { BaseThreshold = 16f, CoversHead = true } },
            { "light_helmet_alternative",                  new EftArmorProfile { BaseThreshold = 18f, CoversHead = true } },
            { "light_tachelm",                             new EftArmorProfile { BaseThreshold = 20f, CoversHead = true } },
            { "light_tachelm_upgrade_medical",             new EftArmorProfile { BaseThreshold = 20f, CoversHead = true } },
            { "ballistichelmet1",                          new EftArmorProfile { BaseThreshold = 24f, CoversHead = true } },
            { "ballistichelmet2",                          new EftArmorProfile { BaseThreshold = 24f, CoversHead = true } },
            { "ballistichelmet3",                          new EftArmorProfile { BaseThreshold = 36f, CoversHead = true } },
            { "piratehelmet",                              new EftArmorProfile { BaseThreshold = 26f, CoversHead = true } },
            { "ironhelmet",                                new EftArmorProfile { BaseThreshold = 22f, CoversHead = true } },
            { "co_capper_helmet",                          new EftArmorProfile { BaseThreshold = 24f, CoversHead = true } },
            { "ballistichelmet_scst",                      new EftArmorProfile { BaseThreshold = 24f, CoversHead = true } },
            { "ballistichelmet_bandit_balaklava",          new EftArmorProfile { BaseThreshold = 26f, CoversHead = true } },
            { "ballistichelmet_bandit_alt2",               new EftArmorProfile { BaseThreshold = 26f, CoversHead = true } },
            { "ballistichelmet_bandit_alt",                new EftArmorProfile { BaseThreshold = 28f, CoversHead = true } },
            { "ballistichelmet_bandit_alt_upgrade",        new EftArmorProfile { BaseThreshold = 28f, CoversHead = true } },
            { "co_bandithelnet",                           new EftArmorProfile { BaseThreshold = 30f, CoversHead = true } },
            { "tachelm_alt",                               new EftArmorProfile { BaseThreshold = 34f, CoversHead = true } },
            { "tacticalhelmet_cap",                        new EftArmorProfile { BaseThreshold = 40f, CoversHead = true } },
            { "tacticalhelmet_cap_upgrade_buff",           new EftArmorProfile { BaseThreshold = 38f, CoversHead = true } },
            { "tacticalhelmet_cap_upgrade_debuff",         new EftArmorProfile { BaseThreshold = 38f, CoversHead = true } },
            { "tacticalhelmet",                            new EftArmorProfile { BaseThreshold = 42f, CoversHead = true } },
            { "tacticalhelmet_upgrade_turrets",            new EftArmorProfile { BaseThreshold = 36f, CoversHead = true } },
            { "tacticalhelmet_upgrade_headgear",           new EftArmorProfile { BaseThreshold = 42f, CoversHead = true } },
            { "assaulthelmet",                             new EftArmorProfile { BaseThreshold = 42f, CoversHead = true } },
            { "heavyriothelmet",                           new EftArmorProfile { BaseThreshold = 48f, CoversHead = true } },
            { "heavyriothelmet_upgrade_scanner",           new EftArmorProfile { BaseThreshold = 48f, CoversHead = true } },
            { "heavyriothelmet_upgrade_armor",             new EftArmorProfile { BaseThreshold = 52f, CoversHead = true } },
            { "heavyriothelmet_upgrade_diving",            new EftArmorProfile { BaseThreshold = 48f, CoversHead = true } },
            { "tacticalhelmet_separatists",                new EftArmorProfile { BaseThreshold = 50f, CoversHead = true } },
            { "tacticalhelmet_separatists_upgrade_inhaler",new EftArmorProfile { BaseThreshold = 50f, CoversHead = true } },
            { "tacticalhelmet_separatists_upgrade_aas",    new EftArmorProfile { BaseThreshold = 50f, CoversHead = true } },

            // Diving Suits & Exosuits (single strongest layer applies vs bullets)
            { "divingsuit",                               new EftArmorProfile { BaseThreshold = 12f, CoversHead = true, CoversTorso = true, CoversLimbs = true } },
            { "divingsuit_upgrade_movement",              new EftArmorProfile { BaseThreshold = 16f, CoversHead = true, CoversTorso = true, CoversLimbs = true } },
            { "divingsuit_upgrade_hearing",               new EftArmorProfile { BaseThreshold = 16f, CoversHead = true, CoversTorso = true, CoversLimbs = true } },
            { "divingsuit_upgrade_insulation",            new EftArmorProfile { BaseThreshold = 14f, CoversHead = true, CoversTorso = true, CoversLimbs = true } },
            { "divingsuit_upgrade_inventory",             new EftArmorProfile { BaseThreshold = 16f, CoversHead = true, CoversTorso = true, CoversLimbs = true } },
            { "divingsuit_upgrade_flak",                  new EftArmorProfile { BaseThreshold = 18f, CoversHead = true, CoversTorso = true, CoversLimbs = true } },
            { "respawndivingsuit",                        new EftArmorProfile { BaseThreshold = 10f, CoversHead = true, CoversTorso = true, CoversLimbs = true } },
            { "divingsuit_improvisedarmor",               new EftArmorProfile { BaseThreshold = 20f, CoversHead = true, CoversTorso = true, CoversLimbs = true } },
            { "divingsuit_improvisedarmor_upgrade_hearing", new EftArmorProfile { BaseThreshold = 20f, CoversHead = true, CoversTorso = true, CoversLimbs = true } },
            { "pucs",                                     new EftArmorProfile { BaseThreshold = 22f, CoversHead = true, CoversTorso = true, CoversLimbs = true } },
            { "pucs_upgrade_propeller",                   new EftArmorProfile { BaseThreshold = 22f, CoversHead = true, CoversTorso = true, CoversLimbs = true } },
            { "pucs_upgrade_shield",                      new EftArmorProfile { BaseThreshold = 24f, CoversHead = true, CoversTorso = true, CoversLimbs = true } },
            { "slipsuit",                                 new EftArmorProfile { BaseThreshold = 24f, CoversHead = true, CoversTorso = true, CoversLimbs = true } },
            { "slipsuit_upgrade_dash",                    new EftArmorProfile { BaseThreshold = 24f, CoversHead = true, CoversTorso = true, CoversLimbs = true } },
            { "slipsuit_upgrade_stealth",                 new EftArmorProfile { BaseThreshold = 24f, CoversHead = true, CoversTorso = true, CoversLimbs = true } },
            { "combatdivingsuit",                         new EftArmorProfile { BaseThreshold = 28f, CoversHead = true, CoversTorso = true, CoversLimbs = true } },
            { "combatdivingsuit_god",                     new EftArmorProfile { BaseThreshold = 36f, CoversHead = true, CoversTorso = true, CoversLimbs = true } },
            { "combatdivingsuit_upgrade_medical",         new EftArmorProfile { BaseThreshold = 28f, CoversHead = true, CoversTorso = true, CoversLimbs = true } },
            { "combatdivingsuit_upgrade_depth",           new EftArmorProfile { BaseThreshold = 34f, CoversHead = true, CoversTorso = true, CoversLimbs = true } },
            { "combatdivingsuit_upgrade_tacnab",          new EftArmorProfile { BaseThreshold = 28f, CoversHead = true, CoversTorso = true, CoversLimbs = true } },
            { "combatdivingsuit_upgrade_hearing",         new EftArmorProfile { BaseThreshold = 28f, CoversHead = true, CoversTorso = true, CoversLimbs = true } },
            { "combatdivingsuit_upgrade_rebreather",      new EftArmorProfile { BaseThreshold = 28f, CoversHead = true, CoversTorso = true, CoversLimbs = true } },
            { "abyssdivingsuit",                          new EftArmorProfile { BaseThreshold = 26f, CoversHead = true, CoversTorso = true, CoversLimbs = true } },
            { "abyssdivingsuit_upgrade_armor",            new EftArmorProfile { BaseThreshold = 34f, CoversHead = true, CoversTorso = true, CoversLimbs = true } },
            { "abyssdivingsuit_upgrade_sonar",            new EftArmorProfile { BaseThreshold = 26f, CoversHead = true, CoversTorso = true, CoversLimbs = true } },
            { "abyssdivingsuit_upgrade_movement",         new EftArmorProfile { BaseThreshold = 26f, CoversHead = true, CoversTorso = true, CoversLimbs = true } },
            { "abyssdivingsuit_upgrade_rebreather",       new EftArmorProfile { BaseThreshold = 26f, CoversHead = true, CoversTorso = true, CoversLimbs = true } },
            { "clownexosuit",                             new EftArmorProfile { BaseThreshold = 35f, CoversHead = true, CoversTorso = true, CoversLimbs = true } },
            { "exoskeleton",                              new EftArmorProfile { BaseThreshold = 22f, CoversTorso = true, CoversLimbs = true } },
            { "exoskeleton_bandit",                       new EftArmorProfile { BaseThreshold = 42f, CoversTorso = true, CoversLimbs = true } },
            { "exosuit",                                  new EftArmorProfile { BaseThreshold = 48f, CoversHead = true, CoversTorso = true, CoversLimbs = true } },
            { "exoskeleton4",                             new EftArmorProfile { BaseThreshold = 40f, CoversHead = true, CoversTorso = true, CoversLimbs = true } },
            { "exoskeleton5",                             new EftArmorProfile { BaseThreshold = 48f, CoversHead = true, CoversTorso = true, CoversLimbs = true } },
            { "exoskeleton3",                             new EftArmorProfile { BaseThreshold = 52f, CoversHead = true, CoversTorso = true, CoversLimbs = true } },
            { "exoskeleton2",                             new EftArmorProfile { BaseThreshold = 58f, CoversHead = true, CoversTorso = true, CoversLimbs = true } },
            { "exoskeleton2_upgrade_reactor",             new EftArmorProfile { BaseThreshold = 58f, CoversHead = true, CoversTorso = true, CoversLimbs = true } },
            { "exoskeleton2_upgrade_blade",               new EftArmorProfile { BaseThreshold = 58f, CoversHead = true, CoversTorso = true, CoversLimbs = true } },
        };

        private static float EffectiveDurabilityThreshold(float baseThreshold, float condition, float maxCondition)
        {
            if (baseThreshold <= 0f || condition <= 0f) { return 0f; }
            float safeMax = maxCondition > 0f ? maxCondition : 100f;
            float ratio = Math.Max(0f, Math.Min(1f, condition / safeMax));
            return baseThreshold * (0.45f + 0.55f * (float)Math.Sqrt(ratio));
        }

        private static void EvaluateArmorItem(
            Item item,
            LimbType limbType,
            ref float bestThreshold,
            ref Item bestWearItem,
            ref string hitArmorId,
            ref bool isPlateLayer)
        {
            if (item == null || item.Removed) { return; }
            string rawId = item.Prefab?.Identifier.Value;
            string id = NormalizeItemId(rawId);
            if (string.IsNullOrEmpty(id)) { return; }

            if (!ArmorMap.TryGetValue(id, out EftArmorProfile profile)) { return; }

            bool isUpperArm = limbType == LimbType.LeftArm || limbType == LimbType.RightArm;
            bool isTorsoOrWaist = limbType == LimbType.Torso || limbType == LimbType.Waist;
            bool usesArmThreshold = false;

            bool covers;
            if (limbType == LimbType.Head)
            {
                covers = profile.CoversHead;
            }
            else if (isTorsoOrWaist)
            {
                covers = profile.CoversTorso;
            }
            else if (profile.CoversLimbs)
            {
                covers = true;
            }
            else if (isUpperArm && profile.ArmThreshold > 0f)
            {
                covers = true;
                usesArmThreshold = true;
            }
            else
            {
                covers = false;
            }
            if (!covers) { return; }

            if (profile.IsCarrier && isTorsoOrWaist && item.OwnInventory != null)
            {
                Item plate = ApiHelpers.SafeGetItemAt(item.OwnInventory, 0);
                if (plate != null && !plate.Removed)
                {
                    string plateId = NormalizeItemId(plate.Prefab?.Identifier.Value ?? string.Empty);
                    if (PlateThresholdMap.TryGetValue(plateId, out float plateBase))
                    {
                        float plateEff = EffectiveDurabilityThreshold(plateBase, plate.Condition, plate.MaxCondition);
                        if (plateEff > bestThreshold)
                        {
                            bestThreshold = plateEff;
                            bestWearItem = plate;
                            hitArmorId = plateId;
                            isPlateLayer = true;
                        }
                    }
                }
            }

            float rawThreshold = usesArmThreshold ? profile.ArmThreshold : profile.BaseThreshold;
            float itemEff = profile.IsDegradable
                ? EffectiveDurabilityThreshold(rawThreshold, item.Condition, item.MaxCondition)
                : (item.Condition > 0f ? rawThreshold : 0f);

            if (itemEff > bestThreshold)
            {
                bestThreshold = itemEff;
                bestWearItem = profile.IsDegradable ? item : null;
                hitArmorId = id;
                isPlateLayer = false;
            }
        }

        private static bool IsArmOverlappingTorso(Character target, Limb hitLimb, Vector2 hitPos)
        {
            if (target?.AnimController == null || hitLimb == null) { return false; }
            LimbType t = hitLimb.type;
            if (t != LimbType.LeftArm && t != LimbType.RightArm
                && t != LimbType.LeftForearm && t != LimbType.RightForearm
                && t != LimbType.LeftHand && t != LimbType.RightHand)
            {
                return false;
            }

            Limb torso = target.AnimController.GetLimb(LimbType.Torso);
            if (torso == null || torso.Removed) { return false; }
            return Math.Abs(hitPos.X - torso.WorldPosition.X) <= 30f
                && Math.Abs(hitPos.Y - torso.WorldPosition.Y) <= 46f;
        }

        private static Affliction MakeAffliction(string id, float strength, Character attacker)
        {
            if (strength <= 0.001f) { return null; }
            if (!AfflictionPrefab.Prefabs.TryGet(id.ToIdentifier(), out AfflictionPrefab prefab)) { return null; }
            Affliction aff = prefab.Instantiate(strength);
            if (aff != null && attacker != null)
            {
                aff.Source = attacker;
            }
            return aff;
        }

        private static bool IsMetallicArmorLayer(string itemId)
        {
            string id = NormalizeItemId(itemId);
            if (string.IsNullOrEmpty(id)) { return false; }
            return id.Equals("eft_plate_3_steel", StringComparison.OrdinalIgnoreCase)
                || id.Equals("ironhelmet", StringComparison.OrdinalIgnoreCase)
                || id.StartsWith("heavyriothelmet", StringComparison.OrdinalIgnoreCase)
                || id.StartsWith("co_riotarmor", StringComparison.OrdinalIgnoreCase)
                || id.StartsWith("exoskeleton", StringComparison.OrdinalIgnoreCase)
                || id.Equals("exosuit", StringComparison.OrdinalIgnoreCase);
        }

        private static Vector2 ResolveHitPosition(Limb hitLimb, Vector2 worldPosition)
        {
            if (hitLimb == null) { return worldPosition; }
            if (worldPosition.LengthSquared() > 0.01f && Vector2.DistanceSquared(worldPosition, hitLimb.WorldPosition) < 120f * 120f)
            {
                return worldPosition;
            }
            return hitLimb.WorldPosition;
        }

        private static Vector2 ResolveShotDirection(Vector2 hitPos, Vector2 attackImpulse, Character attacker)
        {
            if (attackImpulse.LengthSquared() > 0.0001f)
            {
                return Vector2.Normalize(attackImpulse);
            }
            if (attacker != null && !attacker.Removed)
            {
                Vector2 fromAttacker = hitPos - attacker.WorldPosition;
                if (fromAttacker.LengthSquared() > 0.01f)
                {
                    return Vector2.Normalize(fromAttacker);
                }
            }
            return new Vector2(1f, 0f);
        }

        private static Vector2 RotateVector(Vector2 dir, float radians)
        {
            float c = (float)Math.Cos(radians);
            float s = (float)Math.Sin(radians);
            return new Vector2(dir.X * c - dir.Y * s, dir.X * s + dir.Y * c);
        }

        private static float NextConeSpread(float maxSpreadRadians)
        {
            double tri = (Rng.NextDouble() + Rng.NextDouble() - 1.0);
            return (float)(tri * maxSpreadRadians);
        }

        private static void SpawnParticleVanilla(
            string particleId,
            Vector2 origin,
            Vector2 dir,
            Hull hull,
            int count,
            float spreadDegrees,
            float minSpeed,
            float maxSpeed,
            float minForwardJitter,
            float maxForwardJitter,
            float sizeMultiplier,
            bool alignRotationToVelocity)
        {
            if (GameMain.ParticleManager == null || count <= 0) { return; }
            if (!ParticlePrefab.Prefabs.TryGet(particleId.ToIdentifier(), out ParticlePrefab _))
            {
                return;
            }
            float maxRad = spreadDegrees * ((float)Math.PI / 180f);
            for (int i = 0; i < count; i++)
            {
                float spread = NextConeSpread(maxRad);
                Vector2 pDir = RotateVector(dir, spread);
                float centerWeight = 1f - Math.Min(1f, Math.Abs(spread) / Math.Max(0.01f, maxRad)) * 0.35f;
                float speed = (minSpeed + (float)Rng.NextDouble() * (maxSpeed - minSpeed)) * centerWeight;
                float forwardOffset = minForwardJitter + (float)Rng.NextDouble() * (maxForwardJitter - minForwardJitter);
                Vector2 spawnPos = origin + pDir * forwardOffset;
                Vector2 vel = pDir * speed;
                float angle = alignRotationToVelocity
                    ? (float)Math.Atan2(-vel.Y, vel.X)
                    : (float)(Rng.NextDouble() * Math.PI * 2.0);
                var p = GameMain.ParticleManager.CreateParticle(particleId, spawnPos, vel, angle, hull);
                if (p != null)
                {
                    p.Size *= sizeMultiplier;
                }
            }
        }

        public static void SpawnNetworkImpactEffects(
            ushort targetEntityId,
            Vector2 hitPos,
            Vector2 shotDir,
            byte surfaceKind,
            bool penetrated,
            bool isTorsoSize)
        {
            try
            {
                if (GameMain.ParticleManager == null) { return; }
                Character target = targetEntityId != 0 ? Entity.FindEntityByID(targetEntityId) as Character : null;
                Hull hull = target?.CurrentHull;
                Vector2 normDir = shotDir.LengthSquared() > 0.0001f
                    ? Vector2.Normalize(shotDir)
                    : new Vector2(1f, 0f);
                SpawnBallisticImpactEffectsAt(hitPos, normDir, hull, surfaceKind, penetrated, isTorsoSize);
            }
            catch
            {
            }
        }

        private static void SpawnBallisticImpactEffectsAt(
            Vector2 hitPos,
            Vector2 shotDir,
            Hull hull,
            byte surfaceKind,
            bool penetrated,
            bool isTorsoSize)
        {
            if (GameMain.ParticleManager == null) { return; }
            Vector2 backDir = -shotDir;

            if (surfaceKind > 0 && !penetrated)
            {
                if (surfaceKind == 1)
                {
                    SpawnParticleVanilla("weldspark", hitPos, backDir, hull, 9, 20f, 220f, 480f, 1f, 5f, 0.9f, true);
                    SpawnParticleVanilla("finesmoke", hitPos, backDir, hull, 7, 17f, 110f, 270f, 2f, 8f, 0.55f, false);
                    SpawnParticleVanilla("spark", hitPos, backDir, hull, 7, 16f, 160f, 340f, 2f, 7f, 0.32f, false);
                }
                else if (surfaceKind == 2)
                {
                    // Ceramic/UHMWPE plate stopped: fine white/gray aerosol dust cone toward attacker
                    SpawnParticleVanilla("finesmoke", hitPos, backDir, hull, 18, 21f, 120f, 390f, 1f, 10f, 0.55f, false);
                    SpawnParticleVanilla("spark", hitPos, backDir, hull, 14, 18f, 150f, 380f, 1f, 8f, 0.30f, false);
                }
                else
                {
                    // Soft aramid / suit stopped
                    SpawnParticleVanilla("finesmoke", hitPos, backDir, hull, 12, 19f, 110f, 310f, 2f, 9f, 0.50f, false);
                    SpawnParticleVanilla("spark", hitPos, backDir, hull, 9, 16f, 140f, 320f, 2f, 7f, 0.28f, false);
                }
                return;
            }

            if (surfaceKind > 0)
            {
                if (surfaceKind == 1)
                {
                    SpawnParticleVanilla("weldspark", hitPos, backDir, hull, 5, 16f, 160f, 330f, 1f, 4f, 0.8f, true);
                }
                else
                {
                    SpawnParticleVanilla("finesmoke", hitPos, backDir, hull, 7, 17f, 100f, 260f, 2f, 7f, 0.48f, false);
                }
            }

            if (!penetrated) { return; }

            float exitOffset = isTorsoSize ? 18f : 11f;
            Vector2 exitPos = hitPos + shotDir * exitOffset;
            SpawnParticleVanilla("blood", exitPos, shotDir, hull, 16, 24f, 130f, 340f, 0f, 10f, 0.95f, false);
            SpawnParticleVanilla("waterblood", exitPos, shotDir, hull, 26, 20f, 160f, 430f, 0f, 9f, 0.45f, false);
        }

        public static bool ProcessLimbHit(
            Character target,
            Vector2 worldPosition,
            Limb hitLimb,
            ref IEnumerable<Affliction> afflictions,
            ref float stun,
            Vector2 attackImpulse,
            Character attacker,
            ref float damageMultiplier,
            ref float penetration)
        {
            if (target == null || target.Removed || hitLimb == null || afflictions == null)
            {
                return true;
            }

            bool isRemoteClient = GameMain.NetworkMember != null && GameMain.NetworkMember.IsClient;

            // 2026-12-07 -- En solo, les assemblys Client et Server de ce mod sont
            // chargees dans le meme processus, donc les DEUX patchent
            // Character.DamageLimb. Le moteur serveur est autoritaire : il calcule
            // les degats, l'usure des armures et diffuse les VFX d'impact au client
            // local (comme en multijoueur). Si le moteur client executait aussi
            // toute la balle ici, chaque tir serait traite deux fois : etat de
            // l'armure use deux fois, VFX doubles, et le second passage recalculerait
            // les degats avec un damageMultiplier deja remis a 1 par le premier --
            // le multiplicateur d'origine serait ignore.
            // GameMain.IsSingleplayer est le signal client fiable pour le solo :
            // l'assembly GameMain cote client n'expose PAS de propriete Server
            // (verifie par compilation contre Publicized\Barotrauma.dll -- CS0117),
            // alors qu'IsSingleplayer/IsMultiplayer/IsHost y sont bien definis.
            // Un serveur dedie ne charge jamais l'assembly client, et un client
            // multijoueur a isRemoteClient == true : cette condition identifie
            // uniquement le solo -- le client s'efface et le moteur serveur traite
            // le coup une seule fois, exactement comme en multijoueur.
            if (!isRemoteClient && GameMain.IsSingleplayer)
            {
                return true;
            }

            string projId = CurrentProjectileId(attacker, afflictions);
            if (string.IsNullOrEmpty(projId) || !AmmoMap.TryGetValue(projId, out EftAmmoProfile ammo))
            {
                return true;
            }

            bool hasGunshot = false;
            bool hasBluntTrauma = false;
            float baseStunStrength = 0f;
            var extraAfflictions = new List<(string Id, float Strength)>(2);
            foreach (Affliction aff in afflictions)
            {
                if (aff == null) { continue; }
                string aid = aff.Prefab?.Identifier.Value;
                if (string.Equals(aid, "gunshotwound", StringComparison.OrdinalIgnoreCase))
                {
                    hasGunshot = true;
                }
                else if (string.Equals(aid, "blunttrauma", StringComparison.OrdinalIgnoreCase))
                {
                    hasBluntTrauma = true;
                }
                else if (string.Equals(aid, "stun", StringComparison.OrdinalIgnoreCase))
                {
                    baseStunStrength = Math.Max(baseStunStrength, aff.Strength);
                }
                else if (!string.Equals(aid, "bleeding", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(aid))
                {
                    extraAfflictions.Add((aid, aff.Strength));
                }
            }
            if (!hasGunshot && !(ammo.IsBluntOnly && hasBluntTrauma)) { return true; }

            if (!target.IsHuman)
            {
                if (isRemoteClient) { return true; }
                if (Math.Abs(ammo.MonsterMultiplier - 1.0f) > 0.01f)
                {
                    damageMultiplier *= ammo.MonsterMultiplier;
                }
                return true;
            }

            // In Multiplayer, authoritative server computes damage and broadcasts impact VFX to all clients
            if (isRemoteClient)
            {
                return true;
            }

            Vector2 hitPos = ResolveHitPosition(hitLimb, worldPosition);
            Vector2 shotDir = ResolveShotDirection(hitPos, attackImpulse, attacker);
            bool overlapTorso = IsArmOverlappingTorso(target, hitLimb, hitPos);
            bool isTorsoSize = overlapTorso || hitLimb.type == LimbType.Torso || hitLimb.type == LimbType.Waist;

            float bestThreshold = 0f;
            Item bestWearItem = null;
            string hitArmorId = null;
            bool isPlateLayer = false;

            CharacterInventory inv = target.Inventory;
            if (inv != null)
            {
                if (hitLimb.type == LimbType.Head && ApiHelpers.TryFindSlotIndex(inv, InvSlotType.Head, out int headIdx))
                {
                    Item headItem = ApiHelpers.SafeGetItemAt(inv, headIdx);
                    EvaluateArmorItem(headItem, hitLimb.type, ref bestThreshold, ref bestWearItem, ref hitArmorId, ref isPlateLayer);
                }

                if (ApiHelpers.TryFindSlotIndex(inv, ApiHelpers.VestSlotType, out int vestIdx))
                {
                    Item vestItem = ApiHelpers.SafeGetItemAt(inv, vestIdx);
                    EvaluateArmorItem(vestItem, hitLimb.type, ref bestThreshold, ref bestWearItem, ref hitArmorId, ref isPlateLayer);
                    if (overlapTorso)
                    {
                        EvaluateArmorItem(vestItem, LimbType.Torso, ref bestThreshold, ref bestWearItem, ref hitArmorId, ref isPlateLayer);
                    }
                }

                if (ApiHelpers.TryFindSlotIndex(inv, InvSlotType.OuterClothes, out int outerIdx))
                {
                    Item outerItem = ApiHelpers.SafeGetItemAt(inv, outerIdx);
                    EvaluateArmorItem(outerItem, hitLimb.type, ref bestThreshold, ref bestWearItem, ref hitArmorId, ref isPlateLayer);
                    if (overlapTorso)
                    {
                        EvaluateArmorItem(outerItem, LimbType.Torso, ref bestThreshold, ref bestWearItem, ref hitArmorId, ref isPlateLayer);
                    }
                }
            }

            if (bestThreshold <= 0f)
            {
                SpawnBallisticImpactEffectsAt(hitPos, shotDir, target.CurrentHull, surfaceKind: 0, penetrated: !ammo.IsBluntOnly, isTorsoSize: isTorsoSize);
                return true;
            }

            float delta = ammo.Penetration - bestThreshold;
            bool penetrated;
            if (ammo.IsBluntOnly)
            {
                penetrated = false;
            }
            else if (delta >= 6f)
            {
                penetrated = true;
            }
            else if (delta <= -6f)
            {
                penetrated = false;
            }
            else
            {
                double prob = 1.0 / (1.0 + Math.Exp(-delta * 0.45));
                penetrated = Rng.NextDouble() < prob;
            }

            byte surfaceKind = IsMetallicArmorLayer(hitArmorId)
                ? (byte)1
                : (isPlateLayer ? (byte)2 : (byte)3);
            SpawnBallisticImpactEffectsAt(hitPos, shotDir, target.CurrentHull, surfaceKind, penetrated, isTorsoSize);

            float finalGunshot = 0f;
            float finalBlunt = 0f;
            float finalBleed = 0f;
            float armorWear;

            if (penetrated)
            {
                float overPenFactor = Math.Max(0.75f, Math.Min(1.0f, 0.78f + (delta / 50f) * 0.22f));
                finalGunshot = ammo.FleshDamage * overPenFactor * damageMultiplier;
                finalBleed = ammo.Bleed * overPenFactor * damageMultiplier;
                armorWear = (ammo.IsPellet ? 3.5f : 12.0f) * ammo.ArmorWearMult * Math.Max(1.0f, Math.Min(1.9f, ammo.Penetration / Math.Max(15f, bestThreshold)));
            }
            else
            {
                float ratio = Math.Max(0.08f, Math.Min(0.98f, ammo.Penetration / Math.Max(10f, bestThreshold)));
                float wearCurve = 0.08f + 1.92f * (float)Math.Pow(ratio, 2.35);
                if (ammo.IsBluntOnly)
                {
                    finalBlunt = ammo.FleshDamage * (0.20f + 0.20f * ratio) * damageMultiplier;
                    finalGunshot = 0f;
                    finalBleed = 0f;
                    stun *= 0.55f;
                }
                else
                {
                    finalBlunt = ammo.FleshDamage * (0.06f + 0.10f * ratio) * damageMultiplier;
                    finalGunshot = ammo.FleshDamage * (0.03f + 0.05f * ratio) * damageMultiplier;
                    finalBleed = 0f;
                    stun *= 0.65f;
                }
                armorWear = (ammo.IsPellet ? 2.0f : 6.0f) * ammo.ArmorWearMult * wearCurve;
            }

            if (bestWearItem != null && !bestWearItem.Removed && bestWearItem.Condition > 0f)
            {
                float wearScale = isPlateLayer ? 1.0f : 1.15f;
                bestWearItem.Condition = Math.Max(0f, bestWearItem.Condition - armorWear * wearScale);
            }

            var updated = new List<Affliction>(4 + extraAfflictions.Count);
            Affliction gsw = MakeAffliction("gunshotwound", finalGunshot, attacker);
            if (gsw != null) { updated.Add(gsw); }

            Affliction blunt = MakeAffliction("blunttrauma", finalBlunt, attacker);
            if (blunt != null) { updated.Add(blunt); }

            Affliction bleed = MakeAffliction("bleeding", finalBleed, attacker);
            if (bleed != null) { updated.Add(bleed); }

            if (baseStunStrength > 0f)
            {
                float stunScale = penetrated ? 1.0f : (ammo.IsBluntOnly ? 0.55f : 0.65f);
                Affliction st = MakeAffliction("stun", baseStunStrength * stunScale, attacker);
                if (st != null) { updated.Add(st); }
            }

            for (int i = 0; i < extraAfflictions.Count; i++)
            {
                var ex = extraAfflictions[i];
                float scale = penetrated ? 1.0f : 0.35f;
                Affliction extraAff = MakeAffliction(ex.Id, ex.Strength * scale, attacker);
                if (extraAff != null) { updated.Add(extraAff); }
            }

            afflictions = updated;
            damageMultiplier = 1.0f;
            penetration = 1.0f;
            return true;
        }
    }
}

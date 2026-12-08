using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Xml.Linq;
using Barotrauma;
using Barotrauma.Items.Components;
using HarmonyLib;
using Microsoft.Xna.Framework;

namespace ApiMod
{
    // ============================================================
    // API -- Mod C# : moitie SERVEUR (Target="Server" dans ModConfig.xml)
    // ============================================================
    class ApiServerAssemblyPlugin : Barotrauma.LuaCs.IAssemblyPlugin
    {
        private Harmony harmony;

        public void Initialize()
        {
            harmony = new Harmony("api.csharpmod.server");
            int patchedCount = 0;
            foreach (Type type in typeof(ApiServerAssemblyPlugin).Assembly.GetTypes())
            {
                if (!Attribute.IsDefined(type, typeof(HarmonyPatch), false)) { continue; }
                try
                {
                    harmony.CreateClassProcessor(type).Patch();
                    patchedCount++;
                }
                catch (Exception ex)
                {
                    LuaCsLogger.LogError($"[API C# Serveur] Echec du patch {type.FullName} : {ex}");
                }
            }
            LuaCsLogger.Log($"[API C# Serveur] Mod charge ({patchedCount} patches appliques).");
        }

        public void OnLoadCompleted() { }

        public void PreInitPatching() { }

        public void Dispose()
        {
            harmony?.UnpatchSelf();
        }
    }

    // Sous-ensemble de ApiHelpers (CSharp/Client/ApiMod.cs) -- voir les
    // commentaires de chaque membre dans le fichier client pour le detail
    // du raisonnement, non reproduit ici pour eviter la duplication de
    // 2000+ lignes de commentaires. Ne PAS renommer un membre ici sans
    // faire le meme changement cote client : les deux doivent rester des
    // duplicatas fideles l'un de l'autre.
    static class ApiHelpers
    {
        public const int CardSlotIndex = 0;
        public const int BagSlotIndex = 7;

        public static readonly InvSlotType GlassesSlotType = (InvSlotType)16384;
        public const int GlassesSlotIndex = 19;

        public static readonly InvSlotType BeltSlotType = (InvSlotType)32768;
        public const int BeltSlotIndex = GlassesSlotIndex + 1;
        public static readonly InvSlotType BackWeaponSlotType = (InvSlotType)65536;
        public const int BackWeaponSlotIndex = GlassesSlotIndex + 2;
        public static readonly InvSlotType VestSlotType = (InvSlotType)131072;
        public const int VestSlotIndex = GlassesSlotIndex + 3;
        public static readonly InvSlotType FlashlightSlotType = (InvSlotType)262144;
        public const int FlashlightSlotIndex = GlassesSlotIndex + 4;

        private static readonly IEnumerable<Item> EmptyItems = Array.Empty<Item>();

        public static bool SafeGetSlotType(CharacterInventory inventory, int index, out InvSlotType slotType)
        {
            slotType = InvSlotType.None;
            InvSlotType[] slotTypes = inventory?.SlotTypes;
            if (slotTypes == null || index < 0 || index >= slotTypes.Length || index >= inventory.Capacity) { return false; }
            slotType = slotTypes[index];
            return true;
        }

        public static bool TryFindSlotIndex(CharacterInventory inventory, InvSlotType slotType, out int index)
        {
            index = -1;
            InvSlotType[] slotTypes = inventory?.SlotTypes;
            if (slotTypes == null) { return false; }
            int count = Math.Min(inventory.Capacity, slotTypes.Length);
            for (int i = 0; i < count; i++)
            {
                if (slotTypes[i] == slotType)
                {
                    index = i;
                    return true;
                }
            }
            return false;
        }

        public static Item SafeGetItemAt(Inventory inventory, int index)
        {
            if (inventory == null || index < 0 || index >= inventory.Capacity) { return null; }
            return inventory.GetItemAt(index);
        }

        public static IEnumerable<Item> SafeGetItemsAt(Inventory inventory, int index)
        {
            if (inventory == null || index < 0 || index >= inventory.Capacity) { return EmptyItems; }
            return inventory.GetItemsAt(index) ?? EmptyItems;
        }

        public static void RelocateItemSafely(Character character, Item item, bool createNetworkEvent = true)
        {
            if (character?.Inventory == null || item == null) { return; }
            CharacterInventory inventory = character.Inventory;
            if (TryPlaceInHeldContainer(character, item, createNetworkEvent)) { return; }
            if (TryPlaceInWornContainer(character, item, createNetworkEvent)) { return; }
            if (TryFindEmptySlot(inventory, item, character, InvSlotType.Any, createNetworkEvent)) { return; }
            item.Drop(character);
        }

        private static bool TryPlaceInHeldContainer(Character character, Item item, bool createNetworkEvent)
        {
            foreach (Item held in character.HeldItems)
            {
                if (held?.OwnInventory == null) { continue; }
                if (TryPlaceInContainerInventory(held.OwnInventory, item, character, createNetworkEvent)) { return true; }
            }
            return false;
        }

        private static readonly InvSlotType[] WornContainerSlotTypes =
        {
            InvSlotType.Bag, BeltSlotType, VestSlotType, InvSlotType.InnerClothes, InvSlotType.OuterClothes
        };

        private static bool TryPlaceInWornContainer(Character character, Item item, bool createNetworkEvent)
        {
            CharacterInventory inventory = character?.Inventory;
            InvSlotType[] slotTypes = inventory?.SlotTypes;
            if (inventory == null || slotTypes == null) { return false; }
            int count = Math.Min(inventory.Capacity, slotTypes.Length);
            foreach (InvSlotType targetType in WornContainerSlotTypes)
            {
                for (int slotIndex = 0; slotIndex < count; slotIndex++)
                {
                    if (slotTypes[slotIndex] != targetType) { continue; }
                    Item worn = SafeGetItemAt(inventory, slotIndex);
                    if (worn?.OwnInventory == null) { continue; }
                    if (TryPlaceInContainerInventory(worn.OwnInventory, item, character, createNetworkEvent)) { return true; }
                }
            }
            return false;
        }

        private static bool TryPlaceInContainerInventory(Inventory containerInventory, Item item, Character character, bool createNetworkEvent)
        {
            if (containerInventory == null) { return false; }
            for (int i = 0; i < containerInventory.Capacity; i++)
            {
                Item existing = SafeGetItemAt(containerInventory, i);
                if (existing == null || existing.Prefab != item.Prefab) { continue; }
                if (containerInventory.TryPutItem(item, i, false, true, character, createNetworkEvent, false)) { return true; }
            }
            for (int i = 0; i < containerInventory.Capacity; i++)
            {
                if (SafeGetItemAt(containerInventory, i) != null) { continue; }
                if (containerInventory.TryPutItem(item, i, true, true, character, createNetworkEvent, false)) { return true; }
            }
            return false;
        }

        private static bool TryFindEmptySlot(CharacterInventory inventory, Item item, Character character, InvSlotType type, bool createNetworkEvent)
        {
            InvSlotType[] slotTypes = inventory?.SlotTypes;
            if (inventory == null || slotTypes == null) { return false; }
            int count = Math.Min(inventory.Capacity, slotTypes.Length);
            for (int i = 0; i < count; i++)
            {
                if (slotTypes[i] != type) { continue; }
                Item existing = SafeGetItemAt(inventory, i);
                if (existing == null || existing.Prefab != item.Prefab) { continue; }
                if (inventory.TryPutItem(item, i, false, true, character, createNetworkEvent, false)) { return true; }
            }

            for (int i = 0; i < count; i++)
            {
                if (slotTypes[i] != type) { continue; }
                if (SafeGetItemAt(inventory, i) != null) { continue; }
                if (inventory.TryPutItem(item, i, true, true, character, createNetworkEvent, false)) { return true; }
            }
            return false;
        }





        // Objets acceptes dans l'emplacement Lunettes : tous suivent le schema
        // des lunettes thermiques vanilla (Wearable slots="Any,Head"), portes
        // en plus d'un casque. Identique client/serveur.
        // - 2026-09-13 -- Combat Overhaul Legacy : "nvg".
        // - 2026-09-14 -- NT Eyes (demande Nylan) : it_glasses, it_aviators,
        //   it_eyepatch, it_nvg. Verifie dans Xml/Items/miscellenous.xml du
        //   depot public du mod : slots="Any,Head" pour les quatre ; aucun de
        //   ses scripts ne lit un emplacement d'inventaire.
        // - 2026-09-14 -- Combat Overhaul Legacy : "aimaasist" (visiere tactique
        //   AAS, slots="Any,Head", pile), meme schema que "nvg".
        // - 2026-09-15 -- Baroverhaul : "clownvisor" (Clown-O-Vision, slots="Any,Head",
        //   StatusHUD comme le scanner de sante).
        // - 2026-09-15 -- Arakneas : "arak_safetygoggles" et "arak_nvgoggles"
        //   (slots="Any,Head", la seconde avec StatusHUD).
        public static readonly HashSet<Identifier> GlassesIdentifiers = new HashSet<Identifier>
        {
            "healthscanner".ToIdentifier(), "electriciansgoggles".ToIdentifier(), "thermalgoggles".ToIdentifier(),
            "nvg".ToIdentifier(), "co_piratebandana_glasses".ToIdentifier(),
            "it_glasses".ToIdentifier(), "it_aviators".ToIdentifier(), "it_eyepatch".ToIdentifier(), "it_nvg".ToIdentifier(),
            "aimaasist".ToIdentifier(),
            "clownvisor".ToIdentifier(),
            "arak_safetygoggles".ToIdentifier(), "arak_nvgoggles".ToIdentifier(),
        };

        public static bool IsGlassesItem(Item item)
        {
            return item?.Prefab != null && GlassesIdentifiers.Contains(item.Prefab.Identifier);
        }

        public static bool IsInGlassesSlot(Item item)
        {
            if (!(item?.ParentInventory is CharacterInventory inventory)) { return false; }
            if (!TryFindSlotIndex(inventory, GlassesSlotType, out int glassesIndex)) { return false; }
            return SafeGetItemsAt(inventory, glassesIndex).Contains(item);
        }

        public class ManagedItemDef
        {
            public InvSlotType SlotType;
            public int SlotIndex;
            public InvSlotType NativeWearableSlot;

            public float? WornOriginX;
            public float? WornOriginY;
            public float? WornRotation;

            // Duplicata fidele (voir CSharp/Client/ApiMod.cs) -- inerte cote
            // serveur (EnsureSyntheticWearable est strictement client), mais
            // garde ManagedItemDef identique des deux cotes.
            public bool PreserveOriginalWornScale;

            public string WornLimb = "Torso";
            public string WornDepthLimb = "Waist";

            public bool UseHoldableEquip;
        }

        public static readonly Dictionary<string, ManagedItemDef> ManagedItems = new Dictionary<string, ManagedItemDef>
        {
            { "toolbelt", new ManagedItemDef { SlotType = BeltSlotType, SlotIndex = BeltSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "medicinebelt_tier1", new ManagedItemDef { SlotType = BeltSlotType, SlotIndex = BeltSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "medicinebelt_tier2", new ManagedItemDef { SlotType = BeltSlotType, SlotIndex = BeltSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "medicinebelt_tier3", new ManagedItemDef { SlotType = BeltSlotType, SlotIndex = BeltSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            // Duplicata fidele (voir CSharp/Client/ApiMod.cs) : demande
            // joueur (mod Artifacts and Ruins Enhanced).
            { "artifacttransportcase", new ManagedItemDef { SlotType = BeltSlotType, SlotIndex = BeltSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            // 2026-09-15 -- Deep sea Warfare (mode PvP) : copies des ceintures
            // medicales vanilla, meme Wearable slots="Bag".
            { "basicmedicinebelt_tier1", new ManagedItemDef { SlotType = BeltSlotType, SlotIndex = BeltSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "basicmedicinebelt_tier2", new ManagedItemDef { SlotType = BeltSlotType, SlotIndex = BeltSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "basicmedicinebelt_tier3", new ManagedItemDef { SlotType = BeltSlotType, SlotIndex = BeltSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            // 2026-09-15 -- Arakneas : ceinture medicale (Wearable slots="Bag").
            { "arak_medicinebelt", new ManagedItemDef { SlotType = BeltSlotType, SlotIndex = BeltSlotIndex, NativeWearableSlot = InvSlotType.Bag } },

            { "grenadelauncher", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "hmg", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "autoshotgun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "assaultrifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "riotshield", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scrapcannon", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "nucleargun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arcemitter", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },

            { "rifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag, PreserveOriginalWornScale = true } },
            { "shotgun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag, PreserveOriginalWornScale = true } },
            { "shotgununique", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag, PreserveOriginalWornScale = true } },
            { "smg", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag, PreserveOriginalWornScale = true } },
            { "smgunique", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag, PreserveOriginalWornScale = true } },
            { "harpoongun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag, PreserveOriginalWornScale = true } },
            { "harpooncoilrifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag, PreserveOriginalWornScale = true } },
            { "flamer", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag, PreserveOriginalWornScale = true } },
            { "flamerunique", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag, PreserveOriginalWornScale = true } },
            { "handcannon", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag, PreserveOriginalWornScale = true } },
            { "syringegun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag, PreserveOriginalWornScale = true } },
            // 2026-09-14 -- variante vanilla de syringegun (talent de medecin),
            // oubliee jusqu'ici. Meme rendu que syringegun.
            { "advancedsyringegun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag, PreserveOriginalWornScale = true } },
            { "ancientweapon", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag, PreserveOriginalWornScale = true } },
            { "weldingtool", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag, PreserveOriginalWornScale = true } },
            { "plasmacutter", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag, PreserveOriginalWornScale = true } },
            { "sprayer", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag, PreserveOriginalWornScale = true } },
            { "guitar", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag, PreserveOriginalWornScale = true } },
            { "accordion", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag, PreserveOriginalWornScale = true } },
            { "extinguisher", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag, PreserveOriginalWornScale = true } },

            // Compat Tidebreaker Arsenals (voir CSharp/Client/ApiMod.cs).
            { "Autocannon_ASFA", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "XLR94Lorentz", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "EXLaserCarbine", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "EXLaserMachinegun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "Laser_Sniper_EX", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "M41A3Nalb", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "M41A2Nalb", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "M42A2Nalb", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "X45Nalb", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "Leon_Tactical_Pistol", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "Clatter_Carbine_AR", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            // Tactical_Pistol_ALB, Tactical_Machine_Pistol_ALB, TacticalMachete,
            // TacticalSword retires (voir CSharp/Client/ApiMod.cs) : uniquement
            // a une main.
            { "Tactical_Magnum_ALB", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "TESTLMGgun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "Chemrailtest", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "ATAS12_ALB", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "ATCS12_ALB", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "LeverAction_Shotgun_ALB", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            // WornRotation=-90 (voir CSharp/Client/ApiMod.cs).
            { "TacticalGreatSword", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag, WornRotation = -90f } },
            { "TacticalGreatSwordCom", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag, WornRotation = -90f } },

            // Compat Enhanced Armaments / Enhanced Armaments Fuel Expansion /
            // T.S.M MISSIONS -- armes a deux mains (voir CSharp/Client/ApiMod.cs).
            { "scp_anaconda", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_ar50", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_ash12", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_deagle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_m4s90", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_m590", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_mag", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_mdr", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_rsh12", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_scar17", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_scar20", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_sg550", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_smg9", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_ump45", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_val", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_mgl", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_rpg7", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_aa12", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_ak15zlobin", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_granatgevar", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_hk433", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_m107", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_m6", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_ma37", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_magnus", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_railgunlauncher", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_rpt93", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_taucannon", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_uts15", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_vector", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_crowbar", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_dementonitemachete", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_machete", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_physicoriumsword", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_sledge", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_sledgeclown", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_submissionbaton", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_ak103", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_ak74m", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_aks74u", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_g3", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_g36", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_malyuk12", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_pkp", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_saiga12", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_sr2", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_tabuk", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_uzi", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_ak103fractalite", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_sg550fractalite", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_ag4", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_akliv", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_akms", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_annihilator", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_ash12unique", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_condor", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_dmr540", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_domique", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_g43", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_hk21", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_kir", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_lwmmg", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_m14", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_m16a3", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_m200", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_m250", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_m29", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_m35a2", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_m82a1", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_mars", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_mg36", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_p90", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_pkm", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_rifleshotgun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_rsh50", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_smaw", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_spear", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_sr3", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_sv98m", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_usas12", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_welrod", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            // Audit 2026-09-13 : boucliers EA (Wearable natif Bag + Holdable
            // LeftHand, meme cas que riotshield) et soudeur EA (RepairTool,
            // meme cas que weldingtool, Wearable synthetique).
            { "sgt_shield", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_heavyshield", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_protoshield", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scp_contrawelder", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "sgt_bopmr", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "sgt_m90t", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "sgt_pasg", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "sgt_dbs", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "sgt_spas12", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "sgt_levergun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "sgt_vhs", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "sgt_f2k", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "sgt_chemthrowerspitter", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            // Audit 2026-09-13 : oubli, jumeau de sgt_chemthrowerspitter
            // (outil de type lance-flammes, Wearable natif Bag).
            { "sgt_chemthrower", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "sgt_boshotgun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "sgt_bosmg", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "sgt_hpc", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "sgt_apc", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "sgt_pasmg", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "sgt_mp5", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "sgt_heavyblaster", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "sgt_asmd", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "sgt_blaster", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "sgt_rifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "sgt_tavor", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "sgt_scythe", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "sgt_guitar", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "sgt_crowbar", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "sgt_sledge", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "sgt_syringeshotgun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            // Audit 2026-09-13 : outil de colmatage et extincteur EAFE, memes
            // cas que weldingtool et extinguisher vanilla.
            { "sgt_sealingtool", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "sgt_ext", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsmmissions_hxl_ju", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_lin_tool", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_m200", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_scarl", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "suger_boardingaxe", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_grey_pupils", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_zhong", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_m7", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_rpg", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_bazooka", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_m32_launcher", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_mg42", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_moonlight_sword", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_pmf_melee", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_pqc_melee", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_kaishan_knife", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_steel_knife", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_beowulf_melee", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_56", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_81", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_ots11", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_m1", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_88", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_cslr4", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_qbu202", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_amr2", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_m99", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_qbu10", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_qlu11", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_gm6", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_lm_spg1", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_lm_awm", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_lm_m82a1", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_lm_m700", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_lm_ax338", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_sl", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_fkj_aa12", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_sg", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_fkj_striker4", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_fkj_saiga12", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_fkj_origin12", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_lm_ks23", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_fpss", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_lm_spas12", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_m1014", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_ksg", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_lm_dp12", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_lm_ecs12", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_lm_gen12", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_qbs", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_qba221", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_holiday_g11", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_holiday_192", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_holiday_type56", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_jz_c4", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_kep", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_yx", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_thbq", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_gybq", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_xylz", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_zc", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_fy", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_79_smg", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_advanced_95", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_advanced_03", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_qbz_191", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_qbu_191", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_qjb_201", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_qjy_201", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_gravitythrower", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_fire_gun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_fire_gun_nujiang", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "fkj_ammobox", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_ammobox", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "lm_ammobox", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_lm_l85a2", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_lm_famas", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_lm_aug", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_lm_tavor21", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_lm_vhs2", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_lm_mdr", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_lm_rm277", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_lm_m16", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_lm_m16a4", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_lm_m110", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_lm_hk417", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_lm_mk14ebr", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_lm_car15", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_lm_m4", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_lm_hk416", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_lm_mcx", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_lm_mk18", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_lm_g36c", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_lm_g36ka4", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_lm_hk433", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_honeybadger", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_lm_czbren3", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_lm_mcxxws", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_lm_m249", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_lm_mk48", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_lm_m240b", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_lm_m60e6", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_lm_xm250", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_lm_minigun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_lm_ar15", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_lm_mdr_c", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_lm_scarh", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_lm_drh", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_lm_97", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_lm_cz805a1", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_lm_cz806", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_lm_mk46", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_lm_ash12", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_fkj_ak74u", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_fkj_ak74", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_fkj_ak105", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_fkj_akm", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_fkj_ak103", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_fkj_ak12", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_fkj_rpk16", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_fkj_rpd", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_fkj_fal", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_fkj_g3a4", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_fkj_ace52", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_fkj_sg553", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_fkj_jts", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_fkj_saw", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_fkj_pkp", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_fkj_m2", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_fkj_sks", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_fkj_svd", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_fkj_vss", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_fkj_asval", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_fkj_9a91", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_fkj_sr3m", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_fkj_groza", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_fkj_ak103_l", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_fkj_ak105_l", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_fkj_an94", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_fkj_am17", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_fkj_jq430", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_fkj_561a", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_fkj_a545", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_pps43", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_m3", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_1921", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_fkj_ppk20", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_fkj_evo3", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_171", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_js9", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_p90", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_ump45", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_mp5sd", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_vk", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_apc9", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_ar57", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },

            // Audit T.S.M MISSIONS complementaire (2026-09-13) : boucliers
            // anti-emeute a Wearable natif slots="Bag", meme cas que riotshield.
            { "tsm_round_riotshields", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tsm_square_riotshields", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },

            // Compat EK Armory remake (workshop 2995424153), ajoutee le
            // 2026-09-13 (demandes Athena, megabuilder, Marquito). Meme regle
            // que Enhanced Armaments / T.S.M : RangedWeapon ou MeleeWeapon avec
            // prise "RightHand+LeftHand". Aucun Wearable natif, donc Wearable
            // synthetique a reglages automatiques (sprites plus larges que
            // hauts, echelle propre 0.30 a 0.38). Les variantes a accessoire
            // (ek_attachments.xml) sont des identifiants distincts, sans
            // variantof. Exclus : armes a une main (dont ek_riotshield),
            // caisses, drones, charges explosives, ek_drone_multitool.
            { "ek_piperifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "ek_smg", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "ek_torpedorifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "ek_double_shotgun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "ek_tactical_shotgun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "ek_flamethrower", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "ek_alienrifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "ek_dartgun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "ek_mini_smg", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "ek_rocketlauncher", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "ek_gaussrifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "ek_drumlmg", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "ek_battlerifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "ek_beast_ssl", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "ek_laserrifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "ek_hatchet", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "ek_piperifle_flashlight", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "ek_piperifle_laser", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "ek_piperifle_suppressed", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "ek_piperifle_suppressed_flashlight", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "ek_piperifle_suppressed_laser", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "ek_smg_flashlight", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "ek_smg_laser", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "ek_smg_suppressed", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "ek_smg_suppressed_flashlight", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "ek_smg_suppressed_laser", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "ek_mini_smg_flashlight", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "ek_mini_smg_laser", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "ek_mini_smg_suppressed", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "ek_mini_smg_suppressed_flashlight", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "ek_mini_smg_suppressed_laser", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "ek_battlerifle_flashlight", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "ek_battlerifle_laser", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "ek_battlerifle_suppressed", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "ek_battlerifle_suppressed_flashlight", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "ek_battlerifle_suppressed_laser", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "ek_tactical_shotgun_flashlight", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "ek_tactical_shotgun_laser", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "ek_gaussrifle_flashlight", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "ek_gaussrifle_laser", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "ek_laserrifle_flashlight", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "ek_laserrifle_laser", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "ek_drumlmg_flashlight", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "ek_dartgun_flashlight", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "ek_beast_ssl_flashlight", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "ek_torpedorifle_sonarscope", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "ek_rocketlauncher_sonarscope", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },

            { "bandolier", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "bodyarmor", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "safetyharness", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "makeshiftarmor", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "mudraptorshell", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "piratebodyarmor", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },

            // Compat Tidebreaker Arsenals (voir CSharp/Client/ApiMod.cs).
            { "AtlasHeavyVest", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "AtlasArmorRig", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "AtlasHeavyVestmk2", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },

            // Compat Enhanced Armaments / Enhanced Armaments Fuel Expansion /
            // T.S.M MISSIONS (voir CSharp/Client/ApiMod.cs).
            { "scp_heavyvest", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "scp_heavyrig", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "scp_specialrig", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "scp_renegadespecialrig", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "scp_renegadevest", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "scp_renegadeplatecarrier", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "scp_softvest", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "scp_riotvest", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "sgt_securityvest", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "scp_yuirig", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "scp_livrig", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "scp_veronrig", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "scp_marauderrig", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "sgt_boarmorhvy", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "sgt_boarmorhaz", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "sgt_boarmorleg", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "sgt_boarmorsap", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "sgt_mercenaryarmor", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            // Audit 2026-09-13 : manteau blinde EAFE, OuterClothes sans tag
            // diving ni oxygene -- bloquait la combinaison de plongee.
            { "sgt_trenchcoat", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "tsm_bulletproof", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "tsm_general_vest", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "lm_vest_pt", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "lm_vest_elite", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "lm_vest_outpost", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "lm_vest_beowulf", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "lm_vest_occupation", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "fkj_vest_pt", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "fkj_vest_elite", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "fkj_vest_yehuo", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "tsm_advisers_vest", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "tsm_old_vest", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "tsm_ballisticplate_vest", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "tsm_outpost_police_vest", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "tsm_kepcape", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "tsm_bodyarmor_ai", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "tsm_jz_newyear", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },

            // Audit T.S.M MISSIONS complementaire (2026-09-13) : chest rig
            // natif Bag, meme cas que "bandolier" (8 emplacements generiques
            // par classification dynamique, aucun StatusEffect).
            { "tsm_63_gear", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            // Neuf gilets OuterClothes de armor.xml sans entree jusqu'ici : meme
            // cas que tsm_bulletproof (tag vest, aucun tag diving, ni oxygene).
            { "tsm_medical_vest", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "tsm_pmc_vest", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "lm_rapidreaction_vest", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "fkj_heavy_vest", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "tsm_heavy_vest", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "tsm_jz_vest", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "tsm_niaochao_vest", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "tsm_nujiang_vest", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "tsm_mingfu_vest", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "tsm_eyi_suit", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "tsm_rap_suit", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "tsm_vanguard_suit", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "tsm_wh_suit", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },

            // Compat EK Armory remake (workshop 2995424153), ajoutee le
            // 2026-09-13 : memes cas que bodyarmor/makeshiftarmor vanilla --
            // "Any,OuterClothes", tags "smallitem,clothing", aucun tag diving,
            // ni oxygene ni PressureProtection. Sans ca, ces armures prenaient
            // l'emplacement de la combinaison de plongee (rapport Athena).
            // Poche native (3/3/3/4/1, Containable sans StatusEffect) geree
            // par la classification dynamique. ek_shearclaw_outfit volontairement
            // NON gere : tous ses sprites masquent les autres vetements, il
            // risquerait de rendre la combinaison invisible.
            { "ek_marine_armor", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "ek_renegade_armor", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "ek_merc_armor", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "ek_mechanic_armor", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "ek_fire_jumpsuit", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            // Bandouliere EK : meme cas que "bandolier" vanilla (slots="Bag").
            // 9 emplacements GENERIQUES (classification dynamique) -- pas
            // d'ItemReservedSlots : le filtre de munitions vanilla refuserait
            // les munitions EK.
            { "ek_ammobandolier", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.Bag } },

            // Compat Combat Overhaul Legacy (2026-09-13, demande ohio) : armures
            // AJOUTEES par ce mod (le bandolier vanilla qu'il reecrit etait deja
            // gere). OuterClothes, aucun tag diving, aucune source d'oxygene :
            // elles prenaient l'emplacement de la combinaison de plongee.
            { "co_bodyarmor_alt", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "bodyarmor_m", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "separatistbodyarmor_heavy", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "co_riotarmor", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "co_bodyarmor_improvised", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "flaksuit", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "exoskeleton_bandit", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            // 2026-09-14 -- deuxieme passe Combat Overhaul Legacy (demande ohio) et
            // Backpacks (rapport !あなたの死!) : armures oubliees au premier audit.
            // Variantes "upgrade" des armures deja gerees, cadre d'exosquelette
            // DES-5 (meme structure que exoskeleton_bandit, sans tag plongee ni
            // protection de pression), et tacticalbodyarmor de Backpacks.
            { "tacticalbodyarmor", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "bodyarmor_m_upgrade_coverage", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "bodyarmor_m_upgrade_smallitem", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "bodyarmor_upgrade_inventory", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "bodyarmor_upgrade_toughness", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "co_riotarmor_lightweight", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "co_riotarmor_upgrade_injector", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "piratebodyarmor_upgrade_inventory", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "piratebodyarmor_upgrade_funnybelt", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "exoskeleton_unarmored", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            // Systeme de protection active "Ricochet" : porte sur le torse mais
            // natif Bag (Wearable slots="Bag,Any"), comme la bandouliere.
            { "co_aps", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "co_aps_upgrade_inventory", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            // EFT Plate Carriers, Armored Rigs & One-Time Repaired Vests -> dedicated Vest slot
            { "eft_pc_slick", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "eft_pc_coalition", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "eft_pc_separatist", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "eft_pc_juggernaut", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "eft_rig_scout", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "eft_rig_bastion", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "eft_rig_vanguard", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "eft_rig_aegis", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "makeshiftarmor_repaired", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "co_bodyarmor_improvised_repaired", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "flaksuit_repaired", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "bodyarmor_repaired", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "bodyarmor_upgrade_inventory_repaired", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "bodyarmor_upgrade_toughness_repaired", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "piratebodyarmor_repaired", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "piratebodyarmor_upgrade_inventory_repaired", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "co_bodyarmor_alt_repaired", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "bodyarmor_m_repaired", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "bodyarmor_m_upgrade_coverage_repaired", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "bodyarmor_m_upgrade_smallitem_repaired", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "co_riotarmor_lightweight_repaired", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "co_riotarmor_repaired", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "co_riotarmor_upgrade_injector_repaired", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "separatistbodyarmor_heavy_repaired", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            // 2026-09-14 -- Combat Overhaul Legacy, armes a deux mains jouables
            // (102). Regle : RangedWeapon/MeleeWeapon avec RightHand+LeftHand,
            // sans Wearable de vetement, hors variantes PNJ (_noninteractable,
            // hideinmenus). Les identifiants vanilla que COL redefinit (rifle,
            // shotgun, hmg...) sont deja plus haut. Chaque identifiant verifie
            // dans les XML du mod (casse exacte). Revolvers et pistolets a deux
            // mains inclus, meme precedent que le handcannon vanilla.
            { "co_electromedicgun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "co_pocket_railgun_modified", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "co_pocket_railgun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "co_airgun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "co_disposablerocketlaucnher", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "sturmfaust", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "lasergun_co", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "lasergun_sg", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "lasergun_ar", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "concussion_carbine", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "proximityminelauncher", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "powersword", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "co_crossbow", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "nucleargun_alt", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "pyrogenrifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "flamer_co", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "co_iceax", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "co_mace", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "grenadelauncher_m99", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "grenadelauncher-gp", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "grenadelauncher_m500", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "545_carbine", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "545_ar", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "545_ar_uw", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "545_ar_uw_un", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "545_aru", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "groza45", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "545_pipe_ar", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "545_ar_burst_un", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "545_ar_bandit", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "556_carbine", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "556_lever", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "556_ar_com", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "556_smg", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "556_ar", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "556_ar_b", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "556_dmr", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "556_ar_burst", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "carbine_medic", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "57_pistol_tallent", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "57_smg", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "57_pistol_tact", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "762_rifle_obrez", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "rifle_co", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "762pipegun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "762_rifle_unique", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "revolver_762", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "762_rifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "762_rifle_s", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "762_rifle_2", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "machinegun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "machinegun_air", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "machinegun_alt", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "machinegun_unique", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "rifle_machinegun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "45_rifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "45_pistol_uw", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "45pipegun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "45_carbine", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "45_smg_uw2", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "45_smg_uw", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "45_smg", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "revolver_44_com", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "revolver_44", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "44pipegun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "revolver_44_auto", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "autogun_44", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "44_rifle_lever", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "38_carbine", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "38pipegun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "revolver_38_talent", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "revolver_38", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "silencer_38", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "revolver_38_uw", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "38_carbine_2", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "smg9mm_com", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "smg9mm_md", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "smg9mm", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "9mm_carbine", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "9mm_smg_blueprint", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "9_smg_un", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "9mm_smg_alt", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "9mm_smg_water", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "9mm_pistol_water2", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "9pipegun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "939_ar_un", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "939_ar", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "groza9", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "939_ar_tallent", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "shotgun_db_hook", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "shotgun_com", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "shotgun_dbsawnoff", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "shotgun_db", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "shotgun_assalt", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "pipegun12", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "shotgun_water_unique", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "shotgun_water", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "shotgun_water2", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "shotgun_water_unique2", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "shotgun_talent", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "shotgun_toz", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "shotgun_air", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            // 2026-09-15 -- Deep sea Warfare (3147664299) et Baroverhaul (3279470465),
            // cites par abaddon9182 et fournis par l'utilisateur. Meme regle que COL :
            // RangedWeapon/MeleeWeapon/RepairTool avec RightHand+LeftHand, visibles.
            // Deep sea Warfare : 81 armes (mitrailleuses et fusils de precision a
            // Wearable Bag natif, fusils d'assaut, pistolets-mitrailleurs, fusils a
            // pompe, lance-grenades, pistolets a deux mains) + bouclier renforce
            // (Wearable Bag + Holdable a une main, comme riotshield). Exclu : trousse
            // medicale de combat.
            { "AK47gun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "AKMgun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "AKS74Ugun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "AUGA3gun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "9A91gun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "BR18gun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "Grossfussgun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "M16gun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "HK416gun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "HKG56gun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "SteyrAUGgun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "STG44gun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "ASVALgun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "AR56gun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "AK472gun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "Charltongun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "CETMELgun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "ots14gun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "M60gun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "M1918gun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "K3gun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "FNgun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "M249gun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "MG42gun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "Negevgun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "PKMgun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "RPDgun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "SS77gun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "Lewisgun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "HK23gun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "PFRgun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "Brengun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "AK12gun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "AR10gun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "FG42gun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "FNFALgun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "G3gun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "HK417gun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "SCARHgun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "SIGMCXgun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "MK14EBRgun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "Krissgun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "MP34gun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "M3gun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "MP5gun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "MP40gun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "P90gun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "PP19gun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "PPShgun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "Stengun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "UMP45gun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "Anzio20mmgun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "AS50gun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "AWMgun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "BarretM82gun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "Delislegun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "K14gun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "M1carbinegun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "M1garandgun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "M1941Jgun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "marlingun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "winchestergun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "VSSvintorezgun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "SVDdragunovgun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "RSMMinigun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "M1917enfieldgun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "BenelliM4gun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "SPAS12gun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "Ithaca37gun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "doublebarreledshotgun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "KS23gun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "KSG12gun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "strikershotgun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "saiga12gun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arbitergun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "GL06grenadelauncher", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "milkormgl", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "AutomagVgun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "Deserteaglegun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "Kahrp45gun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tec9gun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "reinforcedshield", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            // Baroverhaul : armes et outils a deux mains (fusils gauss, lance-torpilles,
            // outils de reparation, epees et masses a deux mains, vielle a roue comme
            // la guitare vanilla). Exclus : poele, cle legere, pied-de-biche en
            // dementonite, couteau en os (meme choix que les outils vanilla). Les
            // identifiants vanilla qu'il reecrit (hmg, assaultrifle...) sont deja plus haut.
            { "hurdygurdy", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "fanaticmace", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "clownderbuss", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "laserassaultrifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "flooder", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "radthrower", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "gravitygun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "fissilelauncher", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "plasmapistol", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "tadementoniteweldingtool", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "acidstinger", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "alienrestorationrifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "leech", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "semirifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "sgar", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "industrialsledgehammer", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "mudhammer", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "gaussrifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "rivetshotgun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "spinerifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "lmg", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "autocannon", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "antimatrifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "twinlinkedhmg", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "assaultpistol", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "gaussantimatrifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "compactassaultrifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "revolvercarbine", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "zealotzweihander", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "huskedbonescythe", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "gaussdmr", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "flamingsword", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "institutehealingrifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "oblongata", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            // Armures OuterClothes sans tag plongee ni protection de pression :
            // Deep sea Warfare (gilet lourd, harnais Enforcer) et Baroverhaul. Exclu :
            // "jestvest" (gilet explosif a declencher, meme choix que tsm_suecide_vest).
            { "heavyarmorvest", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "enforcerarmorrig", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "coalitionbodyarmor", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "clownbodyarmor", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "alienarmor", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "veteranshell", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "chitaniumarmor", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "fanaticrobes", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            // 2026-09-15 -- Arakneas' Mod (3151699889, question de Crimsonered, fichiers
            // fournis par l'utilisateur). Armes et outils a deux mains visibles
            // (RangedWeapon/MeleeWeapon/RepairTool, sans Projectile), 66 avec Wearable Bag
            // natif, et ses deux boucliers (comme riotshield). Exclus : objets gag ou
            // non-armes (pierres, parpaings, gants, chaise pliante, sac poubelle,
            // peluche, talismans, jetpack, pistolet de developpeur), munitions et obus,
            // objets caches. Identifiants vanilla qu'il reecrit : deja plus haut.
            { "arak_4gashotgun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_airgun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_aliengun1", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_aliengun2", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_aliengun3", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_aliengun4", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_alofsshotgun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_aluminiumbat", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_anchormelee", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_ancientgun1", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_ancientgun2", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_ancientgun3", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_ancientgun4", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_antiarmorrifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_antimaterialrifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_antimaterialselfloader", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_antiquebattlerifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_antiquehmg", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_antiquemachinepistol", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_antiquerifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_antiqueshotgun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_antiquesmg", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_armingsword", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_arquebus", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_autogrenadelauncher", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_bananalauncher", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_basicassaultrifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_basiccarbine", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_bastardsword", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_batteringram", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_billhook", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_biocollimator", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_blooddrainer", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_bloodextractor", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_blowbackar", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_boltactionrifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_bonkahonka", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_bullpuphandcannon", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_bullpupsmg", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_burton", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_candycane", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_canegun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_causticizer", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_chainsaw", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_chainshotgun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_chauchat", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_chemcoilassaultrifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_chemcoilbattlerifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_chemcoilhmg", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_chemcoilmachinepistol", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_chemcoilpistol", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_chemcoilrevolver", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_chemcoilrifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_chemcoilshotgun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_chemcoilsmg", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_claymoresword", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_claymoretwo", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_clownhmg", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_clownsemiautorifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_clownshotgun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_combatrifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_combatshotgun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_compactgrenadelauncher", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_conscriptar", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_covertrifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_covertsmg", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_cratehammer", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_cultautoshotgun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_cultistassaultrifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_cultistsmg", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_cultrifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_cutlass", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_dbsg", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_deadeyerifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_disposablegrenadelauncher", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_disposablehandgun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_disposablerocketlauncher", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_disposableshotgun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_dispoweldingtool", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_dmr", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_drumshotgun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_einhorn", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_executionersword", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_exppdw", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_exsanguinator", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_ferrosurger1", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_ferrosurger2", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_ferrosurger3", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_ferrosurger5", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_fireaxe", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_fissioncollider", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_fissionrifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_flamberge", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_flaregun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_fractalgun1", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_fractalgun2", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_fractalgun3", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_fractalgun4", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_frontierrifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_frontiersmg", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_frosineextinguisher", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_frosinesprayer", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_frosthrower", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_fsmg", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_fusionpistol", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_fusionrifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_fusionscattergun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_gammagun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_gausscarbine", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_gaussdriver", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_gaussrifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_giggledevil", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_gpmg", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_grenaderifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_handheldautocannon", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_heavyautopistol", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_heavyflamer", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_heavyfrosthrower", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_heavymachete", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_heavymachinerifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_heavypistol1", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_heavypistol2", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_heavysteamer", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_honkabonka", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_huskminelauncher", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_huskscythe", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_indunailgun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_industrialsaw", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_infantryrifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_injectorhammer", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_insurrectionistassaultrifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_jackalpistol", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_junkcannon", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_katana", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_lasblaster", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_laserborer", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_lasercarbine", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_lasercaster", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_lasercharger", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_laserdriver", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_laserrifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_leadpipe", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_leechsword", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_leveractioncarbine", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_liberatorar", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_lightautoshotgun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_lightgrenadelauncher", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_lmg", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_longsword", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_lungemine", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_macrowave", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_mailboxhammer", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_makeshiftar", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_makeshiftbattlerifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_makeshiftcrossbow", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_makeshiftdoublebarrel", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_makeshifthmg", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_makeshiftmachete", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_makeshiftpipeshotgun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_makeshiftpumpactionshotgun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_makeshiftrifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_makeshiftsmg", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_medicalstaff", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_meleeplank", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_meltdownprojector", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_microwave", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_militantar", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_minigun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_molochrifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_mopknife", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_msamr", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_mspa", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_mutilator", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_nailgun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_newbroadside", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_nockgun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_nuclearcutter", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_nuclearwelder", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_oldbroadside", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_omniaxe", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_oppressorar", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_ornamentalsword", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_painhammer", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_photonpistol", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_piezostaff", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_piledriver1", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_piledriver2", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_piledriver3", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_plasblaster", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_plasmacarbine", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_plasmacaster", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_plasmarifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_pneumaharpooner", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_pocketfissileaccelerator", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_portablecrematorium", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_pumpactiongrenadelauncher", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_pumprifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_putridkukri", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_quadrocketlauncher", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_quickdrawrevolver", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_radiationrifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_railcannon", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_rapidfusionaccelerator", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_recoillessrifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_regiciderifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_renegaderifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_renegadesmg", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_resistancesword", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_riotstick", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_rocketlauncher", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_rollingrifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_rotarygrenadelauncher", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_sawbladelauncher", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_sawbladeslinger", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_sawedcarbine", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_scrapbuster", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_shockmallet", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_shortyshotgun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_shotel", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_shovel", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_skinnergun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_slaghammer", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_sledgehammer", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_spearmelee", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_sportcarbine", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_squaresword", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_stopsign", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_stunrifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_suppressedassaultrifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_suppressedbattlerifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_suppressedpdw", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_survivalrifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_syringemace", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_tableleg", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_tacticalassaultrifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_thresherrifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_thunderbuss", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_tridentmelee", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_vanguardlmr", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_vanguardrifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_ventilationgun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_vibrosword", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_watcherwarhammer", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_welrod", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_zinclockbussy", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_zinclockmusket", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_zweihänder", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_shellshield", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arak_heavyshield", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            // Arakneas : armures OuterClothes. Exclues : arak_chitinarmor,
            // arak_concretearmor, arak_trashsuit (hideotherwearables="true" : elles
            // cacheraient la combinaison portee dessous, meme choix que
            // ek_shearclaw_outfit).
            { "arak_coalitionlightarmor", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "arak_separatistlightarmor", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "arak_salvagedarmorlight", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "arak_salvagedarmormedium", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "arak_salvagedarmorheavy", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "arak_mudraptorshell", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "arak_tacticalbodyarmor", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "arak_vanguardarmor", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "arak_insurrectionistbodyarmor", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "arak_frontierarmor", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "arak_jesterbodyarmor", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "arak_inquisitorbodyarmor", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "arak_clownbodyarmor", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "arak_cultistbodyarmor", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "arak_riotbodyarmor", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "arak_rustarmor1", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "arak_rustarmor2", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },

            { "flashlight", new ManagedItemDef {
                SlotType = FlashlightSlotType, SlotIndex = FlashlightSlotIndex,
                NativeWearableSlot = InvSlotType.Head, UseHoldableEquip = true
            } },
            // 2026-09-14 -- lampes torches de T.S.M (tsm_flashlight,
            // tsm_flashlight_t) et de Combat Overhaul Legacy (flashlight_t,
            // aussi accessoire d'arme) : copies du Holdable vanilla
            // (slots="Any,RightHand,LeftHand,Head", LightComponent, pile).
            { "tsm_flashlight", new ManagedItemDef { SlotType = FlashlightSlotType, SlotIndex = FlashlightSlotIndex, NativeWearableSlot = InvSlotType.Head, UseHoldableEquip = true } },
            { "tsm_flashlight_t", new ManagedItemDef { SlotType = FlashlightSlotType, SlotIndex = FlashlightSlotIndex, NativeWearableSlot = InvSlotType.Head, UseHoldableEquip = true } },
            { "flashlight_t", new ManagedItemDef { SlotType = FlashlightSlotType, SlotIndex = FlashlightSlotIndex, NativeWearableSlot = InvSlotType.Head, UseHoldableEquip = true } },
            // 2026-09-15 -- Arakneas : deux lampes torches, meme Holdable que la
            // lampe vanilla (slots="Any,RightHand,LeftHand,Head", LightComponent).
            { "arak_oldflashlight", new ManagedItemDef { SlotType = FlashlightSlotType, SlotIndex = FlashlightSlotIndex, NativeWearableSlot = InvSlotType.Head, UseHoldableEquip = true } },
            { "arak_proflashlight", new ManagedItemDef { SlotType = FlashlightSlotType, SlotIndex = FlashlightSlotIndex, NativeWearableSlot = InvSlotType.Head, UseHoldableEquip = true } },
        };

        private static readonly Dictionary<ItemPrefab, ManagedItemDef> DynamicManagedItemCache =
            new Dictionary<ItemPrefab, ManagedItemDef>();

        private static readonly Identifier[] ExcludedNonWeaponContainerTags =
        {
            "bag".ToIdentifier(), "backpack".ToIdentifier(), "crate".ToIdentifier(), "ammobox".ToIdentifier(),
            "mobilecontainer".ToIdentifier(), "container".ToIdentifier(), "diving".ToIdentifier(),
            "deepdiving".ToIdentifier(), "deepdivinglarge".ToIdentifier(), "oxygensource".ToIdentifier(),
            "toolbelt".ToIdentifier(), "bandolier".ToIdentifier(), "vest".ToIdentifier()
        };

        private static ManagedItemDef ClassifyDynamicBackWeapon(Item item)
        {
            Holdable holdable = item.GetComponent<Holdable>();
            if (holdable == null) { return null; }

            Wearable wearable = item.GetComponent<Wearable>();
            if (wearable?.AllowedSlots != null)
            {
                foreach (InvSlotType slot in wearable.AllowedSlots)
                {
                    if (slot == InvSlotType.Head || slot == InvSlotType.Headset
                        || slot == InvSlotType.InnerClothes || slot == InvSlotType.OuterClothes
                        || slot == InvSlotType.Card)
                    {
                        return null;
                    }
                }
            }

            bool isWeaponOrTool = item.GetComponent<RangedWeapon>() != null
                || item.GetComponent<MeleeWeapon>() != null
                || item.GetComponent<RepairTool>() != null
                || item.GetComponent<Sprayer>() != null;

            bool hasContainer = item.GetComponent<ItemContainer>() != null;
            if (hasContainer && !isWeaponOrTool) { return null; }

            if (!isWeaponOrTool)
            {
                foreach (Identifier tag in ExcludedNonWeaponContainerTags)
                {
                    if (item.HasTag(tag)) { return null; }
                }
            }

            bool hasNativeBagWearable = wearable?.AllowedSlots != null && wearable.AllowedSlots.Contains(InvSlotType.Bag);
            bool isTwoHanded = holdable.AllowedSlots != null
                && holdable.AllowedSlots.Any(s => s.HasFlag(InvSlotType.RightHand) && s.HasFlag(InvSlotType.LeftHand));

            if (hasNativeBagWearable || (isTwoHanded && isWeaponOrTool))
            {
                return new ManagedItemDef
                {
                    SlotType = BackWeaponSlotType,
                    SlotIndex = BackWeaponSlotIndex,
                    NativeWearableSlot = InvSlotType.Bag
                };
            }
            return null;
        }

        public static bool TryGetManagedItem(Item item, out ManagedItemDef def)
        {
            def = null;
            if (item?.Prefab == null || IsGlassesItem(item)) { return false; }
            if (ManagedItems.TryGetValue(item.Prefab.Identifier.Value, out def)) { return true; }

            if (DynamicManagedItemCache.TryGetValue(item.Prefab, out def))
            {
                return def != null;
            }

            def = ClassifyDynamicBackWeapon(item);
            DynamicManagedItemCache[item.Prefab] = def;
            return def != null;
        }

        private static readonly Dictionary<string, ContentXElement> SyntheticWearableElements = new Dictionary<string, ContentXElement>();

        private static readonly FieldInfo PickableAllowedSlotsField =
            typeof(Pickable).GetField("allowedSlots", BindingFlags.NonPublic | BindingFlags.Instance);

        public static void EnsureHoldableAcceptsManagedSlot(Item item, ManagedItemDef def)
        {
            Holdable holdable = item?.GetComponent<Holdable>();
            if (holdable == null || PickableAllowedSlotsField == null) { return; }
            if (PickableAllowedSlotsField.GetValue(holdable) is List<InvSlotType> slots && !slots.Contains(def.SlotType))
            {
                slots.Add(def.SlotType);
            }
        }

        public static void EnsurePickableAcceptsManagedSlot(Pickable pickable, ManagedItemDef def)
        {
            if (pickable == null || PickableAllowedSlotsField == null) { return; }
            if (PickableAllowedSlotsField.GetValue(pickable) is List<InvSlotType> slots && !slots.Contains(def.SlotType))
            {
                slots.Add(def.SlotType);
            }
        }

        // ============================================================
        // 2026-12-08 -- MP fix: ground toolbelt falls back to the floor
        // ~1s after being picked up.
        //
        // A managed item lying on the ground next to an outpost NPC can keep a
        // stale Pickable.picker pointing at a living NPC: it was set when the
        // NPC's loadout equipped the item and never cleared when the item ended
        // up back on the ground. Character.CanInteractWith on the server then
        // refuses the pickup of any other character ("Picker != self && Picker
        // != null && !Picker.IsDead"), so the server never stores the item in an
        // inventory while the client has already predicted it into the belt slot.
        // Around 1s later (syncItemsDelay) Inventory.ApplyReceivedState drops the
        // predicted item because the server never confirmed it.
        //
        // ClearStaleGroundPickers removes such stale pickers so the vanilla
        // pickup checks can succeed. It only touches items that are:
        //   - on the ground (ParentInventory == null; worn/held items are left
        //     untouched),
        //   - managed API items (toolbelt, glasses, vest, back weapon, flashlight),
        //   - not mid timed-pick (activePicker == null),
        //   - picked by a living character other than the one interacting.
        // ============================================================
        private static readonly FieldInfo PickablePickerField =
            typeof(Pickable).GetField("picker", BindingFlags.NonPublic | BindingFlags.Instance);

        private static readonly FieldInfo PickableActivePickerField =
            typeof(Pickable).GetField("activePicker", BindingFlags.NonPublic | BindingFlags.Instance);

        public static void ClearStaleGroundPickers(Item item, Character self)
        {
            if (item == null || item.Removed || item.ParentInventory != null) { return; }
            if (!TryGetManagedItem(item, out var def) || def == null) { return; }
            List<ItemComponent> components = item.Components;
            if (components == null) { return; }
            foreach (ItemComponent component in components)
            {
                if (!(component is Pickable pickable) || PickablePickerField == null) { continue; }
                Character picker = pickable.Picker;
                if (picker == null || picker == self || picker.IsDead) { continue; }
                if (PickableActivePickerField != null && PickableActivePickerField.GetValue(pickable) is Character) { continue; }
                PickablePickerField.SetValue(pickable, null);
            }
        }

        public static void EnsureSyntheticWearable(Item item, ManagedItemDef def)
        {
            if (item?.Prefab == null || def == null) { return; }
            if (item.GetComponent<Wearable>() != null) { return; }

            string id = item.Prefab.Identifier.Value;
            if (!SyntheticWearableElements.TryGetValue(id, out ContentXElement contentElement))
            {
                Sprite sprite = item.Sprite;
                string texturePath = sprite?.FilePath?.Value;
                if (sprite == null || string.IsNullOrEmpty(texturePath)) { return; }

                Rectangle rect = sprite.SourceRect;

                bool isWiderThanTall = rect.Width > rect.Height;
                float rotation = def.WornRotation ?? (isWiderThanTall ? 90f : 0f);

                const float TargetVerticalShift = 18f;
                const float TargetHorizontalShift = 10f;
                const float TargetHorizontalShiftUpright = 20f;
                float effWidth = rect.Width * item.Scale;
                float effHeight = rect.Height * item.Scale;
                float originX, originY;
                if (isWiderThanTall)
                {
                    originX = def.WornOriginX ?? (effWidth > 0.01f ? 0.5f - TargetVerticalShift / effWidth : 0.5f);
                    originY = def.WornOriginY ?? (effHeight > 0.01f ? 0.5f + TargetHorizontalShift / effHeight : 0.5f);
                }
                else
                {
                    originX = def.WornOriginX ?? (effWidth > 0.01f ? 0.5f + TargetHorizontalShiftUpright / effWidth : 0.5f);
                    originY = def.WornOriginY ?? (effHeight > 0.01f ? 0.5f + TargetVerticalShift / effHeight : 0.5f);
                }
                string origin = $"{originX.ToString(System.Globalization.CultureInfo.InvariantCulture)},{originY.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
                XElement spriteElement = new XElement("sprite",
                    new XAttribute("texture", texturePath),
                    new XAttribute("sourcerect", $"{rect.X},{rect.Y},{rect.Width},{rect.Height}"),
                    new XAttribute("limb", def.WornLimb),
                    string.IsNullOrEmpty(def.WornDepthLimb) ? null : new XAttribute("depthlimb", def.WornDepthLimb),
                    new XAttribute("origin", origin),
                    new XAttribute("rotation", rotation.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                    new XAttribute("inherittexturescale", "true"));
                XElement wearableElement = new XElement("Wearable",
                    new XAttribute("slots", "Bag"),
                    spriteElement);

                contentElement = new ContentXElement(item.Prefab.ConfigElement.ContentPackage, wearableElement);
                SyntheticWearableElements[id] = contentElement;
            }

            try
            {
                item.AddComponent(new Wearable(item, contentElement));
            }
            catch (Exception ex)
            {
                LuaCsLogger.Log($"[API C# Serveur] Echec injection Wearable synthetique pour {id} : {ex}");
            }
        }

        public static bool IsRestoringInventory;

        public static bool IsInManagedSlot(Item item, ManagedItemDef def)
        {
            if (def == null || !(item?.ParentInventory is CharacterInventory inventory)) { return false; }
            if (!TryFindSlotIndex(inventory, def.SlotType, out int slotIndex)) { return false; }
            return SafeGetItemsAt(inventory, slotIndex).Contains(item);
        }

        public static bool IsAcceptedInVanillaAnySlot(Item item)
        {
            if (item == null) { return false; }
            foreach (Pickable pickable in item.GetComponents<Pickable>())
            {
                if (pickable.AllowedSlots != null && pickable.AllowedSlots.Contains(InvSlotType.Any)) { return true; }
            }
            return false;
        }

        private static readonly HashSet<string> WeldingFuelIdentifiers = new HashSet<string>
        {
            "weldingfueltank", "incendiumfueltank",
        };
        private static readonly HashSet<string> OxygenSourceIdentifiers = new HashSet<string>
        {
            "oxygentank", "oxygenitetank",
        };
        private static readonly HashSet<string> WantsWeldingFuelOnly = new HashSet<string>
        {
            "weldingtool", "flamer", "flamerunique",
        };

        public static void VetoFuelTankMismatch(ItemContainer container, Item item, ref bool result)
        {
            if (!result) { return; }

            string ownerId = container?.Item?.Prefab?.Identifier.Value;
            string candidateId = item?.Prefab?.Identifier.Value;
            if (ownerId == null || candidateId == null) { return; }

            if (WantsWeldingFuelOnly.Contains(ownerId) && OxygenSourceIdentifiers.Contains(candidateId))
            {
                result = false;
            }
            else if (ownerId == "plasmacutter" && WeldingFuelIdentifiers.Contains(candidateId))
            {
                result = false;
            }
        }
    }

    // ============================================================
    // Patches -- duplicatas fideles de CSharp/Client/ApiMod.cs (memes noms
    // de classe, meme logique). Voir le fichier client pour l'explication
    // detaillee de chacun.
    // ============================================================

    [HarmonyPatch(typeof(Item), nameof(Item.AllowedSlots), MethodType.Getter)]
    static class Patch_Item_AllowedSlots
    {
        static void Postfix(Item __instance, ref IEnumerable<InvSlotType> __result)
        {
            if (!(__result is HashSet<InvSlotType> allowedSlots)) { return; }

            if (ApiHelpers.TryGetManagedItem(__instance, out var def)
                && def.SlotType != ApiHelpers.BackWeaponSlotType
                && def.SlotType != ApiHelpers.FlashlightSlotType)
            {
                allowedSlots.Add(def.SlotType);
            }
        }
    }

    [HarmonyPatch(typeof(ItemContainer), nameof(ItemContainer.CanBeContained), new Type[] { typeof(Item) })]
    static class Patch_FuelTankMismatch_Single
    {
        static void Postfix(ItemContainer __instance, Item item, ref bool __result)
        {
            ApiHelpers.VetoFuelTankMismatch(__instance, item, ref __result);
        }
    }

    [HarmonyPatch(typeof(ItemContainer), nameof(ItemContainer.CanBeContained), new Type[] { typeof(Item), typeof(int) })]
    static class Patch_FuelTankMismatch_Indexed
    {
        static void Postfix(ItemContainer __instance, Item item, ref bool __result)
        {
            ApiHelpers.VetoFuelTankMismatch(__instance, item, ref __result);
        }
    }

    [HarmonyPatch(typeof(CharacterInventory), nameof(CharacterInventory.CanBePutInSlot), new Type[] { typeof(Item), typeof(int), typeof(bool), typeof(bool) })]
    static class Patch_CanBePutInSlot
    {
        static bool Prefix(CharacterInventory __instance, Item item, int i, bool ignoreCondition, ref bool __result)
        {
            if (!ApiHelpers.SafeGetSlotType(__instance, i, out InvSlotType targetSlotType)) { return true; }

            if (targetSlotType == ApiHelpers.GlassesSlotType)
            {
                if (!ApiHelpers.IsGlassesItem(item)) { return true; }
                if (ApiHelpers.SafeGetItemAt(__instance, i) != null) { return true; }
                __result = true;
                return false;
            }

            if (targetSlotType == InvSlotType.Head && ApiHelpers.IsGlassesItem(item))
            {
                __result = false;
                return false;
            }

            if (targetSlotType == InvSlotType.Head
                && ApiHelpers.TryGetManagedItem(item, out var flashlightDef)
                && flashlightDef.SlotType == ApiHelpers.FlashlightSlotType)
            {
                __result = false;
                return false;
            }

            if (targetSlotType == ApiHelpers.BeltSlotType
                || targetSlotType == ApiHelpers.BackWeaponSlotType
                || targetSlotType == ApiHelpers.VestSlotType
                || targetSlotType == ApiHelpers.FlashlightSlotType)
            {
                if (!ApiHelpers.TryGetManagedItem(item, out var def) || def.SlotType != targetSlotType) { return true; }
                if (ApiHelpers.SafeGetItemAt(__instance, i) != null) { return true; }
                __result = true;
                return false;
            }

            if (targetSlotType == InvSlotType.Bag && ApiHelpers.TryGetManagedItem(item, out _))
            {
                __result = false;
                return false;
            }

            if (targetSlotType == InvSlotType.OuterClothes
                && ApiHelpers.TryGetManagedItem(item, out var outerClothesDef)
                && outerClothesDef.SlotType == ApiHelpers.VestSlotType)
            {
                __result = false;
                return false;
            }

            if ((targetSlotType == InvSlotType.LeftHand || targetSlotType == InvSlotType.RightHand)
                && item?.GetComponent<Holdable>() is Holdable holdable
                && ApiHelpers.TryGetManagedItem(item, out var backDef)
                && backDef.SlotType == ApiHelpers.BackWeaponSlotType
                && ApiHelpers.IsInManagedSlot(item, backDef)
                && holdable.AllowedSlots != null
                && holdable.AllowedSlots.Any(s => s.HasFlag(targetSlotType)))
            {
                if (ApiHelpers.SafeGetItemAt(__instance, i) != null) { return true; }
                __result = true;
                return false;
            }

            return true;
        }
    }

    [HarmonyPatch(typeof(CharacterInventory), nameof(CharacterInventory.TryPutItem),
        new Type[] { typeof(Item), typeof(int), typeof(bool), typeof(bool), typeof(Character), typeof(bool), typeof(bool), typeof(bool), typeof(bool), typeof(bool) })]
    static class Patch_TryPutItem_Index
    {
        private static readonly MethodInfo PutItemMethod =
            typeof(CharacterInventory).GetMethod("PutItem", BindingFlags.Instance | BindingFlags.NonPublic);

        [ThreadStatic]
        private static bool isPerformingCustomMove;

        static bool Prefix(CharacterInventory __instance, Item item, int index, bool __2, Character user, bool createNetworkEvent, ref bool __result)
        {
            if (!ApiHelpers.SafeGetSlotType(__instance, index, out InvSlotType targetSlotType)) { return true; }
            bool allowSwapping = __2;

            if (targetSlotType == ApiHelpers.GlassesSlotType)
            {
                if (!ApiHelpers.IsGlassesItem(item)) { return true; }
                return TryPutIntoManagedSlot(__instance, item, index, null, allowSwapping, user, createNetworkEvent, ref __result);
            }

            if (targetSlotType == InvSlotType.Head && ApiHelpers.IsGlassesItem(item))
            {
                __result = false;
                return false;
            }

            if (targetSlotType == InvSlotType.Head
                && ApiHelpers.TryGetManagedItem(item, out var flashlightDef)
                && flashlightDef.SlotType == ApiHelpers.FlashlightSlotType)
            {
                __result = false;
                return false;
            }

            if (targetSlotType == ApiHelpers.BeltSlotType
                || targetSlotType == ApiHelpers.BackWeaponSlotType
                || targetSlotType == ApiHelpers.VestSlotType
                || targetSlotType == ApiHelpers.FlashlightSlotType)
            {
                if (!ApiHelpers.TryGetManagedItem(item, out var def) || def.SlotType != targetSlotType) { return true; }
                return TryPutIntoManagedSlot(__instance, item, index, def, allowSwapping, user, createNetworkEvent, ref __result);
            }

            if (targetSlotType == InvSlotType.Bag && ApiHelpers.TryGetManagedItem(item, out var bagDef))
            {
                return RedirectToManagedSlot(__instance, item, bagDef, user, createNetworkEvent, ref __result);
            }

            if (targetSlotType == InvSlotType.OuterClothes
                && ApiHelpers.TryGetManagedItem(item, out var outerClothesDef)
                && outerClothesDef.SlotType == ApiHelpers.VestSlotType)
            {
                return RedirectToManagedSlot(__instance, item, outerClothesDef, user, createNetworkEvent, ref __result);
            }

            if (!isPerformingCustomMove
                && (targetSlotType == InvSlotType.LeftHand || targetSlotType == InvSlotType.RightHand)
                && ApiHelpers.TryGetManagedItem(item, out var backDef)
                && backDef.SlotType == ApiHelpers.BackWeaponSlotType
                && ApiHelpers.IsInManagedSlot(item, backDef)
                && item.GetComponent<Holdable>() is Holdable holdable
                && holdable.AllowedSlots != null
                && holdable.AllowedSlots.Any(s => s.HasFlag(targetSlotType)))
            {
                return TryMoveBackWeaponToHands(__instance, item, index, holdable, allowSwapping, user, createNetworkEvent, ref __result);
            }

            return true;
        }

        private static bool TryPutIntoManagedSlot(
            CharacterInventory inventory, Item item, int index, ApiHelpers.ManagedItemDef def,
            bool allowSwapping, Character user, bool createNetworkEvent, ref bool result)
        {
            if (PutItemMethod == null || inventory == null || index < 0 || index >= inventory.Capacity) { return true; }

            Item existing = ApiHelpers.SafeGetItemAt(inventory, index);
            if (existing == item)
            {
                result = true;
                return false;
            }

            if (existing != null)
            {
                if (!allowSwapping)
                {
                    result = false;
                    return false;
                }

                Inventory sourceInventory = item.ParentInventory;
                int sourceIndex = sourceInventory?.FindIndex(item) ?? -1;
                Character owner = user ?? (inventory.Owner as Character);

                existing.GetComponent<Wearable>()?.Unequip(owner);
                existing.GetComponent<Holdable>()?.Unequip(owner);
                existing.GetComponent<StatusHUD>()?.Unequip(owner);
                inventory.RemoveItem(existing);

                PutItemMethod.Invoke(inventory, new object[] { item, index, user, true, createNetworkEvent, true });
                if (def != null && !def.UseHoldableEquip)
                {
                    item.GetComponent<Holdable>()?.Unequip(owner);
                }

                bool swappedBack = false;
                if (sourceInventory != null && sourceIndex >= 0 && sourceIndex < sourceInventory.Capacity)
                {
                    swappedBack = sourceInventory.TryPutItem(existing, sourceIndex, true, false, user, createNetworkEvent, false, true);
                }
                if (!swappedBack)
                {
                    if (owner != null) { ApiHelpers.RelocateItemSafely(owner, existing, createNetworkEvent); }
                    else { existing.Drop(user); }
                }

                result = true;
                return false;
            }

            PutItemMethod.Invoke(inventory, new object[] { item, index, user, true, createNetworkEvent, true });
            if (def != null && !def.UseHoldableEquip)
            {
                Character owner = user ?? (inventory.Owner as Character);
                item.GetComponent<Holdable>()?.Unequip(owner);
            }
            result = true;
            return false;
        }

        private static bool TryMoveBackWeaponToHands(
            CharacterInventory inventory, Item item, int targetHandIndex, Holdable holdable,
            bool allowSwapping, Character user, bool createNetworkEvent, ref bool result)
        {
            Character owner = user ?? (inventory.Owner as Character);
            bool twoHanded = holdable.AllowedSlots.Any(s => s.HasFlag(InvSlotType.RightHand) && s.HasFlag(InvSlotType.LeftHand));

            var requiredIndices = new List<int>();
            if (twoHanded && ApiHelpers.TryFindSlotIndex(inventory, InvSlotType.LeftHand, out int leftIdx))
            {
                requiredIndices.Add(leftIdx);
            }
            if (twoHanded && ApiHelpers.TryFindSlotIndex(inventory, InvSlotType.RightHand, out int rightIdx) && !requiredIndices.Contains(rightIdx))
            {
                requiredIndices.Add(rightIdx);
            }
            if (!requiredIndices.Contains(targetHandIndex)) { requiredIndices.Add(targetHandIndex); }

            var displaced = new List<Item>();
            foreach (int handIdx in requiredIndices)
            {
                Item held = ApiHelpers.SafeGetItemAt(inventory, handIdx);
                if (held != null && held != item && !displaced.Contains(held))
                {
                    displaced.Add(held);
                }
            }

            if (displaced.Count > 0 && !allowSwapping)
            {
                result = false;
                return false;
            }

            bool hasBackSlot = ApiHelpers.TryFindSlotIndex(inventory, ApiHelpers.BackWeaponSlotType, out int backSlotIndex);
            bool swapDisplacedToBack = displaced.Count == 1
                && ApiHelpers.TryGetManagedItem(displaced[0], out var displacedDef)
                && displacedDef.SlotType == ApiHelpers.BackWeaponSlotType
                && hasBackSlot
                && ApiHelpers.SafeGetItemAt(inventory, backSlotIndex) == null
                && PutItemMethod != null;

            isPerformingCustomMove = true;
            try
            {
                item.GetComponent<Wearable>()?.Unequip(owner);
                item.GetComponent<Holdable>()?.Unequip(owner);
                item.GetComponent<StatusHUD>()?.Unequip(owner);
                inventory.RemoveItem(item);

                foreach (Item d in displaced)
                {
                    d.GetComponent<Wearable>()?.Unequip(owner);
                    d.GetComponent<Holdable>()?.Unequip(owner);
                    inventory.RemoveItem(d);
                }

                bool placed = inventory.TryPutItem(item, targetHandIndex, false, false, user, swapDisplacedToBack ? false : createNetworkEvent, false, true);
                if (!placed)
                {
                    if (PutItemMethod != null && hasBackSlot)
                    {
                        PutItemMethod.Invoke(inventory, new object[] { item, backSlotIndex, user, false, false, false });
                    }
                    else
                    {
                        item.Drop(user);
                    }
                    foreach (Item d in displaced)
                    {
                        if (!inventory.TryPutItem(d, targetHandIndex, false, false, user, false, false, false)
                            && !inventory.TryPutItem(d, user))
                        {
                            if (owner != null) { ApiHelpers.RelocateItemSafely(owner, d, false); }
                            else { d.Drop(user); }
                        }
                    }
                    result = false;
                    return false;
                }

                if (swapDisplacedToBack)
                {
                    PutItemMethod.Invoke(inventory, new object[] { displaced[0], backSlotIndex, user, false, createNetworkEvent, true });
                }
                else
                {
                    foreach (Item d in displaced)
                    {
                        if (owner != null) { ApiHelpers.RelocateItemSafely(owner, d, createNetworkEvent); }
                        else { d.Drop(user); }
                    }
                }

                result = true;
                return false;
            }
            finally
            {
                isPerformingCustomMove = false;
            }
        }

        private static bool RedirectToManagedSlot(CharacterInventory inventory, Item item, ApiHelpers.ManagedItemDef def, Character user, bool createNetworkEvent, ref bool result)
        {
            if (def == null || !ApiHelpers.TryFindSlotIndex(inventory, def.SlotType, out int targetSlotIndex))
            {
                return true;
            }
            if (ReferenceEquals(item.ParentInventory, inventory) && ApiHelpers.SafeGetItemsAt(inventory, targetSlotIndex).Contains(item))
            {
                result = true;
                return false;
            }
            if (ApiHelpers.SafeGetItemAt(inventory, targetSlotIndex) != null)
            {
                if (ApiHelpers.IsRestoringInventory)
                {
                    // 2026-12-07 -- voir le commentaire equivalent cote client :
                    // le Drop() inconditionnel envoyait l'objet au sol meme quand
                    // un emplacement libre existait ailleurs ; le Postfix tentait
                    // ensuite RelocateItemSafely, mais l'objet avait deja touche
                    // le sol. Meme ordre de rattrapage (contenu tenu -> contenu
                    // porte -> emplacement Any vide -> Drop en dernier recours),
                    // sans l'etape intermediaire "au sol" -- ici avec
                    // createNetworkEvent par defaut (true), comme le Postfix.
                    Character owner = user ?? (inventory.Owner as Character);
                    if (owner != null)
                    {
                        ApiHelpers.RelocateItemSafely(owner, item);
                    }
                    else
                    {
                        item.Drop(user);
                    }
                }
                result = false;
                return false;
            }
            if (PutItemMethod == null)
            {
                result = false;
                return false;
            }
            PutItemMethod.Invoke(inventory, new object[] { item, targetSlotIndex, user, true, createNetworkEvent, true });
            if (!def.UseHoldableEquip)
            {
                Character owner = user ?? (inventory.Owner as Character);
                item.GetComponent<Holdable>()?.Unequip(owner);
            }
            result = true;
            return false;
        }

        static void Postfix(CharacterInventory __instance, Item item, int index, Character user, ref bool __result)
        {
            if (__result) { return; }
            if (!ApiHelpers.IsRestoringInventory) { return; }
            if (item == null || item.Removed || item.ParentInventory != null) { return; }

            if (!ApiHelpers.SafeGetSlotType(__instance, index, out InvSlotType slotType)) { return; }
            bool isManagedSlotType = slotType == ApiHelpers.BeltSlotType || slotType == ApiHelpers.BackWeaponSlotType
                || slotType == ApiHelpers.VestSlotType || slotType == ApiHelpers.FlashlightSlotType
                || slotType == ApiHelpers.GlassesSlotType;

            bool isManagedItemInNativeSlot = (slotType == InvSlotType.Bag || slotType == InvSlotType.OuterClothes)
                && ApiHelpers.TryGetManagedItem(item, out _);

            if (!isManagedSlotType && !isManagedItemInNativeSlot) { return; }

            Character owner = user ?? (__instance.Owner as Character);
            if (owner == null) { return; }

            ApiHelpers.RelocateItemSafely(owner, item);
            __result = true;
        }
    }

    [HarmonyPatch(typeof(Character), nameof(Character.SpawnInventoryItemsRecursive))]
    static class Patch_SpawnInventoryItemsRecursive_ReentranceFlag
    {
        private static int depth = 0;

        static void Prefix()
        {
            depth++;
            ApiHelpers.IsRestoringInventory = true;
        }

        // 2026-12-07 -- Finalizer au lieu de Postfix (parite avec le client) :
        // si l'appel original leve une exception en plein placement, un
        // Postfix ne s'execute jamais et "depth" restait > 0 --
        // IsRestoringInventory bloque a true pour le reste de la partie, et
        // chaque TryPutItem Ulterieur vers un emplacement gere occupe
        // finissait en Drop() de l'objet. Le Finalizer s'execute comme un
        // finally.
        static void Finalizer()
        {
            depth--;
            if (depth <= 0)
            {
                depth = 0;
                ApiHelpers.IsRestoringInventory = false;
            }
        }
    }

    [HarmonyPatch(typeof(CharacterInventory), "PutItem")]
    static class Patch_PutItem_RedirectManagedFromBag
    {
        private static readonly MethodInfo PutItemMethod =
            typeof(CharacterInventory).GetMethod("PutItem", BindingFlags.Instance | BindingFlags.NonPublic);

        [ThreadStatic]
        private static bool isRedirectingToHands;

        private static int FindFreeHandSlotForItem(CharacterInventory inventory, Item item)
        {
            Holdable holdable = item?.GetComponent<Holdable>();
            if (inventory == null || holdable?.AllowedSlots == null) { return -1; }

            bool hasRight = ApiHelpers.TryFindSlotIndex(inventory, InvSlotType.RightHand, out int rightIdx);
            bool hasLeft = ApiHelpers.TryFindSlotIndex(inventory, InvSlotType.LeftHand, out int leftIdx);

            bool twoHanded = holdable.AllowedSlots.Any(s => s.HasFlag(InvSlotType.RightHand) && s.HasFlag(InvSlotType.LeftHand));
            if (twoHanded)
            {
                if (hasRight && hasLeft
                    && ApiHelpers.SafeGetItemAt(inventory, rightIdx) == null
                    && ApiHelpers.SafeGetItemAt(inventory, leftIdx) == null)
                {
                    return rightIdx;
                }
                return -1;
            }

            if (holdable.AllowedSlots.Any(s => s.HasFlag(InvSlotType.RightHand))
                && hasRight && ApiHelpers.SafeGetItemAt(inventory, rightIdx) == null)
            {
                return rightIdx;
            }
            if (holdable.AllowedSlots.Any(s => s.HasFlag(InvSlotType.LeftHand))
                && hasLeft && ApiHelpers.SafeGetItemAt(inventory, leftIdx) == null)
            {
                return leftIdx;
            }
            return -1;
        }

        static bool Prefix(CharacterInventory __instance, Item item, int i, Character user, bool removeItem, bool createNetworkEvent, bool triggerOnInsertedEffects)
        {
            if (!ApiHelpers.SafeGetSlotType(__instance, i, out InvSlotType slotType)) { return true; }

            if (slotType == InvSlotType.Head && ApiHelpers.IsGlassesItem(item)
                && ReferenceEquals(item.ParentInventory, __instance) && ApiHelpers.IsInGlassesSlot(item))
            {
                return false;
            }
            if (slotType != InvSlotType.Bag && slotType != InvSlotType.OuterClothes) { return true; }
            if (!ApiHelpers.TryGetManagedItem(item, out var def)) { return true; }
            if (!ApiHelpers.TryFindSlotIndex(__instance, def.SlotType, out int targetSlotIndex)) { return true; }

            try
            {
                if (ReferenceEquals(item.ParentInventory, __instance)
                    && ApiHelpers.SafeGetItemsAt(__instance, targetSlotIndex).Contains(item))
                {
                    return false;
                }

                if (def.SlotType == ApiHelpers.BackWeaponSlotType
                    && !isRedirectingToHands
                    && !ApiHelpers.IsRestoringInventory
                    && !ReferenceEquals(item.ParentInventory, __instance))
                {
                    int targetHandIndex = FindFreeHandSlotForItem(__instance, item);
                    if (targetHandIndex >= 0)
                    {
                        isRedirectingToHands = true;
                        try
                        {
                            if (__instance.TryPutItem(item, targetHandIndex, false, false, user, createNetworkEvent, false, triggerOnInsertedEffects))
                            {
                                return false;
                            }
                        }
                        finally
                        {
                            isRedirectingToHands = false;
                        }
                    }
                }

                if (ApiHelpers.SafeGetItemAt(__instance, targetSlotIndex) != null)
                {
                    Character owner = user ?? (__instance.Owner as Character);
                    if (owner != null) { ApiHelpers.RelocateItemSafely(owner, item, createNetworkEvent); }
                    else { item.Drop(user); }
                    return false;
                }
                if (PutItemMethod == null) { return false; }

                PutItemMethod.Invoke(__instance, new object[] { item, targetSlotIndex, user, removeItem, createNetworkEvent, triggerOnInsertedEffects });
                if (!def.UseHoldableEquip)
                {
                    Character owner = user ?? (__instance.Owner as Character);
                    item.GetComponent<Holdable>()?.Unequip(owner);
                }
                return false;
            }
            catch (Exception ex)
            {
                LuaCsLogger.LogError("[API C# Serveur] Exception dans Patch_PutItem_RedirectManagedFromBag (objet '" + item?.Prefab?.Identifier.Value + "', inventaire de '" + __instance?.Owner?.ToString() + "') -- capturee, repli sur le comportement natif : " + ex);
                return true;
            }
        }
    }

    [HarmonyPatch(typeof(CharacterInventory), nameof(CharacterInventory.IsInLimbSlot))]
    static class Patch_IsInLimbSlot_Glasses
    {
        static void Postfix(Item item, InvSlotType limbSlot, ref bool __result)
        {
            if (__result) { return; }
            if (limbSlot != InvSlotType.Head) { return; }
            if (!ApiHelpers.IsGlassesItem(item)) { return; }
            if (!ApiHelpers.IsInGlassesSlot(item)) { return; }
            __result = true;
        }
    }

    [HarmonyPatch(typeof(CharacterInventory), nameof(CharacterInventory.IsInLimbSlot))]
    static class Patch_IsInLimbSlot_Managed
    {
        static void Postfix(Item item, InvSlotType limbSlot, ref bool __result)
        {
            if (__result) { return; }
            if (item == null) { return; }
            if (!ApiHelpers.TryGetManagedItem(item, out var def)) { return; }
            if (def.NativeWearableSlot != limbSlot) { return; }
            if (!ApiHelpers.IsInManagedSlot(item, def)) { return; }
            __result = true;
        }
    }

    // 2026-09-13 -- etat "porte" cote SERVEUR pour nos emplacements (trouve
    // en analysant le rapport Niko is cute! sur les lunettes en
    // multijoueur). Confirme sur la source du jeu : les modificateurs de
    // degats d'une armure sont lus dans Limb.WearingItems (Limb.cs), et c'est
    // le serveur qui calcule les degats en multijoueur. Une armure posee par
    // glisser-deposer dans le Gilet (ServerEventRead, puis
    // Patch_TryPutItem_Index, qui ne fait que PutItem) ou restauree en debut
    // de manche n'etait jamais "equipee" cote serveur : elle ne protegeait
    // pas. Equipement seulement au changement de contenu ; jamais de
    // Wearable synthetique ici ; lampe torche (Holdable) exclue.
    [HarmonyPatch(typeof(Character), nameof(Character.Update))]
    static class Patch_ServerWornItemEquipSync
    {
        private static readonly InvSlotType[] TrackedSlotTypes =
        {
            ApiHelpers.GlassesSlotType, ApiHelpers.BeltSlotType, ApiHelpers.BackWeaponSlotType, ApiHelpers.VestSlotType
        };
        private static readonly Dictionary<(Character, InvSlotType), Item> lastSeen = new Dictionary<(Character, InvSlotType), Item>();
        private static double nextPruneTime;
        private static double lastErrorLogTime = -999.0;

        static void Postfix(Character __instance)
        {
            try
            {
                Character character = __instance;
                if (character == null || character.Removed) { return; }
                CharacterInventory inventory = character.Inventory;
                if (inventory?.SlotTypes == null) { return; }

                foreach (InvSlotType trackedType in TrackedSlotTypes)
                {
                    if (!ApiHelpers.TryFindSlotIndex(inventory, trackedType, out int slotIndex)) { continue; }
                    var key = (character, trackedType);
                    Item current = ApiHelpers.SafeGetItemAt(inventory, slotIndex);
                    lastSeen.TryGetValue(key, out Item previous);
                    if (current == previous)
                    {
                        // 2026-09-14 -- meme objet, desequipe sans quitter son
                        // emplacement (TryPutItem fait item.Unequip puis le repose
                        // par PutItem seul) : on le reequipe.
                        Wearable sameWearable = current?.GetComponent<Wearable>();
                        if (sameWearable != null && !sameWearable.IsActive) { sameWearable.Equip(character); }
                        continue;
                    }
                    lastSeen[key] = current;

                    if (previous != null && !previous.Removed
                        && !(previous.ParentInventory is CharacterInventory otherInv && otherInv.Owner is Character otherOwner && otherOwner != character))
                    {
                        previous.GetComponent<Wearable>()?.Unequip(character);
                    }
                    if (current != null && ApiHelpers.TryGetManagedItem(current, out var currentDef) && !currentDef.UseHoldableEquip)
                    {
                        Holdable currentHoldable = current.GetComponent<Holdable>();
                        if (currentHoldable != null && currentHoldable.IsActive && !character.HeldItems.Contains(current))
                        {
                            currentHoldable.Unequip(character);
                        }
                    }
                    current?.GetComponent<Wearable>()?.Equip(character);
                }

                double now = Timing.TotalTime;
                if (now >= nextPruneTime)
                {
                    nextPruneTime = now + 10.0;
                    foreach (var staleKey in lastSeen.Keys.Where(k => k.Item1 == null || k.Item1.Removed).ToList())
                    {
                        lastSeen.Remove(staleKey);
                    }
                }
            }
            catch (Exception ex)
            {
                double now = Timing.TotalTime;
                if (now - lastErrorLogTime < 5.0) { return; }
                lastErrorLogTime = now;
                LuaCsLogger.LogError("[API C# Serveur] Exception dans Patch_ServerWornItemEquipSync : " + ex);
            }
        }
    }



    // ============================================================
    // 2026-09-14 -- compatibilite avec les mods qui demandent "cet objet
    // est-il porte dans tel TYPE d'emplacement ?" (forme predicate de
    // Character.HasEquippedItem). Nos emplacements dedies ont des types
    // inedits (1024 a 16384) qu'aucun autre mod ne connait : un gilet dans
    // notre emplacement Gilet repond "non" a "porte en OuterClothes ?".
    // Cas prouve dans la source publique d'ItemOptimizer (present dans la
    // liste de mods du rapport lampe torche de 萌萌の小兔子,
    // ColdStorageDetector.IsModOptEligible) : tout objet d'inventaire qui
    // n'est pas porte en main/Head/InnerClothes/OuterClothes/Headset voit
    // sa mise a jour ralentie -- lampe de notre emplacement Lampe, lunettes
    // thermiques et armures du Gilet compris (effets par image casses).
    // Pour un objet dans son emplacement dedie, le predicat est donc aussi
    // essaye avec son emplacement natif (Head pour la lampe et les
    // lunettes, OuterClothes ou Bag pour le Gilet, Bag pour la Ceinture et
    // l'arme dans le dos). Aucun effet sur le jeu de base : ses seuls
    // appels avec predicat testent les MAINS (AIObjectiveCombat,
    // ItemContainer), jamais un de ces emplacements natifs. La forme avec
    // slotType explicite reste geree par Patch_HasEquippedItem_Managed.
    // Identique client/serveur.
    // ============================================================
    [HarmonyPatch(typeof(Character), nameof(Character.HasEquippedItem),
        new Type[] { typeof(Item), typeof(InvSlotType?), typeof(Func<InvSlotType, bool>) })]
    static class Patch_HasEquippedItem_NativeSlotPredicate
    {
        static void Postfix(Item item, InvSlotType? slotType, Func<InvSlotType, bool> predicate, ref bool __result)
        {
            if (__result || item == null || slotType.HasValue || predicate == null) { return; }
            try
            {
                if (ApiHelpers.IsGlassesItem(item) && ApiHelpers.IsInGlassesSlot(item))
                {
                    __result = predicate(InvSlotType.Head);
                    return;
                }
                if (!ApiHelpers.TryGetManagedItem(item, out var def)) { return; }
                if (!ApiHelpers.IsInManagedSlot(item, def)) { return; }
                __result = predicate(def.NativeWearableSlot);
            }
            catch (Exception)
            {
                // Predicat d'un autre mod : ne jamais faire echouer l'appelant.
            }
        }
    }

    [HarmonyPatch(typeof(Character), nameof(Character.HasEquippedItem),
        new Type[] { typeof(Item), typeof(InvSlotType?), typeof(Func<InvSlotType, bool>) })]
    static class Patch_HasEquippedItem_Managed
    {
        static void Postfix(Item item, InvSlotType? slotType, ref bool __result)
        {
            if (__result || item == null || slotType == null) { return; }
            if (!ApiHelpers.TryGetManagedItem(item, out var def)) { return; }
            if (!def.UseHoldableEquip) { return; }
            if (def.NativeWearableSlot != slotType.Value) { return; }
            if (!ApiHelpers.IsInManagedSlot(item, def)) { return; }
            __result = true;
        }
    }

    [HarmonyPatch(typeof(Pickable), nameof(Pickable.OnPicked),
        new Type[] { typeof(Character), typeof(bool), typeof(bool) })]
    static class Patch_PickableOnPicked_AllowManagedSlot
    {
        static void Prefix(Pickable __instance)
        {
            Item item = __instance?.Item;
            if (!ApiHelpers.TryGetManagedItem(item, out var def)) { return; }
            if (def.SlotType == ApiHelpers.BackWeaponSlotType) { return; }
            ApiHelpers.EnsurePickableAcceptsManagedSlot(__instance, def);
        }
    }


    // Parite avec le client (2026-09-12) -- voir
    // Patch_PickableOnPicked_NeverGhostItem dans CSharp/Client/ApiMod.cs
    // pour l'explication complete. Pickable.OnPicked etant du code
    // PARTAGE, le meme fantome peut naitre cote serveur : un objet
    // annonce ramasse avec succes mais present dans aucun inventaire, et
    // dont le corps physique vient d'etre desactive.
    [HarmonyPatch(typeof(Pickable), nameof(Pickable.OnPicked),
        new Type[] { typeof(Character), typeof(bool), typeof(bool) })]
    static class Patch_PickableOnPicked_NeverGhostItem
    {
        static void Postfix(Pickable __instance, Character picker, bool __result)
        {
            if (!__result) { return; }
            Item item = __instance?.Item;
            if (item == null || item.Removed) { return; }
            if (item.ParentInventory != null) { return; }

            LuaCsLogger.Log("[API C#] Ramassage annonce reussi alors que l'objet '"
                + item.Prefab?.Identifier.Value
                + "' n'est dans aucun inventaire -- repose au sol pour ne pas le perdre.");
            item.Drop(picker);
        }
    }

    // ============================================================
    // 2026-12-08 -- MP fix: ground toolbelt falls back to the floor ~1s after
    // pickup. See ApiHelpers.ClearStaleGroundPickers for the full explanation.
    // Character.CanInteractWith(Item, out float, bool, bool) is the server-side
    // choke point of the pickup input path (UpdateNetInput -> thin overload ->
    // this overload). Clearing stale pickers here, before the vanilla checks run,
    // lets the server accept the pickup so its inventory state matches the
    // client prediction and ApplyReceivedState stops dropping the item.
    // ============================================================
    [HarmonyPatch]
    static class Patch_CharacterCanInteractWith_ClearStaleGroundPicker
    {
        // The 4-param overload (Item, out float, bool, bool) is resolved at runtime
        // via TargetMethods: an "out float" parameter cannot be written as a
        // compile-time constant inside the [HarmonyPatch] attribute, because
        // typeof(float).MakeByRefType() is a method call, not a constant expression.
        static IEnumerable<MethodBase> TargetMethods()
        {
            MethodInfo m = AccessTools.Method(typeof(Character), "CanInteractWith",
                new Type[] { typeof(Item), typeof(float).MakeByRefType(), typeof(bool), typeof(bool) });
            if (m != null) { yield return m; }
        }

        static void Prefix(Character __instance, Item item)
        {
            ApiHelpers.ClearStaleGroundPickers(item, __instance);
        }
    }

    // ============================================================
    // Injecte les 5 emplacements dedies d'API dans Human.xml cote serveur,
    // en parite exacte avec CSharp/Client/ApiMod.cs.
    // ============================================================
    [HarmonyPatch(typeof(CharacterInventory), nameof(CharacterInventory.ParseSlotTypes))]
    static class Patch_InjectApiInventorySlots
    {
        private static readonly string[] ExtraSlots =
        {
            "16384", "32768", "65536", "131072", "262144"
        };

        private static readonly string[] VanillaHumanSlotPattern =
        {
            "Card", "Headset", "Head", "InnerClothes", "OuterClothes", "LeftHand", "RightHand", "Bag",
            "Any", "Any", "Any", "Any", "Any", "Any", "Any", "Any", "Any", "Any", "HealthInterface"
        };

        private static readonly string[] VanillaHuman115ProstheticTail =
        {
            "RightHandProsthetic", "LeftHandProsthetic", "RightLegProsthetic", "LeftLegProsthetic"
        };

        private static bool MatchesVanillaHuman115SlotStructure(string[] slots)
        {
            int expected = VanillaHumanSlotPattern.Length + VanillaHuman115ProstheticTail.Length;
            if (slots == null || slots.Length != expected) { return false; }
            for (int i = 0; i < VanillaHumanSlotPattern.Length; i++)
            {
                if (!string.Equals(slots[i]?.Trim(), VanillaHumanSlotPattern[i], StringComparison.OrdinalIgnoreCase)) { return false; }
            }
            for (int i = 0; i < VanillaHuman115ProstheticTail.Length; i++)
            {
                if (!string.Equals(slots[VanillaHumanSlotPattern.Length + i]?.Trim(), VanillaHuman115ProstheticTail[i], StringComparison.OrdinalIgnoreCase)) { return false; }
            }
            return true;
        }

        private static bool MatchesVanillaHumanSlotStructure(string[] slots)
        {
            if (MatchesVanillaHuman115SlotStructure(slots)) { return true; }
            if (slots == null || slots.Length != VanillaHumanSlotPattern.Length) { return false; }
            for (int i = 0; i < slots.Length; i++)
            {
                if (!string.Equals(slots[i]?.Trim(), VanillaHumanSlotPattern[i], StringComparison.OrdinalIgnoreCase)) { return false; }
            }
            return true;
        }

        private const int VanillaHumanSlotCount = 19;
        private static readonly HashSet<string> ReportedNonVanillaLayouts = new HashSet<string>();

        private static bool HasApiBlockAt(string[] slots, int offset)
        {
            if (slots == null || offset < 0 || offset + ExtraSlots.Length > slots.Length) { return false; }
            for (int i = 0; i < ExtraSlots.Length; i++)
            {
                if (slots[offset + i]?.Trim() != ExtraSlots[i]) { return false; }
            }
            return true;
        }

        static void Postfix(ContentXElement element, ref string[] __result)
        {
            string species = element?.Parent?.GetAttributeString("SpeciesName", "") ?? "";
            bool isHuman = string.Equals(species, "Human", StringComparison.OrdinalIgnoreCase);

            if (!isHuman && !MatchesVanillaHumanSlotStructure(__result)) { return; }

            string[] slots = __result ?? Array.Empty<string>();

            if (HasApiBlockAt(slots, slots.Length - ExtraSlots.Length) || HasApiBlockAt(slots, VanillaHumanSlotCount)) { return; }

            if (slots.Length == VanillaHumanSlotCount)
            {
                __result = slots.Concat(ExtraSlots).ToArray();
                return;
            }

            if (MatchesVanillaHuman115SlotStructure(slots))
            {
                __result = slots.Take(VanillaHumanSlotCount).Concat(ExtraSlots).Concat(slots.Skip(VanillaHumanSlotCount)).ToArray();
                return;
            }

            string[] basePart = new string[VanillaHumanSlotCount];
            bool[] used = new bool[slots.Length];
            int missing = 0;
            for (int v = 0; v < VanillaHumanSlotCount; v++)
            {
                int match = -1;
                for (int i = 0; i < slots.Length; i++)
                {
                    string slotName = slots[i]?.Trim() ?? string.Empty;
                    if (!used[i] && string.Equals(slotName, VanillaHumanSlotPattern[v], StringComparison.OrdinalIgnoreCase)) { match = i; break; }
                }
                if (match >= 0)
                {
                    used[match] = true;
                    basePart[v] = slots[match];
                }
                else
                {
                    basePart[v] = VanillaHumanSlotPattern[v];
                    missing++;
                }
            }
            var otherModSlots = new List<string>();
            for (int i = 0; i < slots.Length; i++)
            {
                if (!used[i] && slots[i] != null) { otherModSlots.Add(slots[i]); }
            }

            __result = basePart.Concat(ExtraSlots).Concat(otherModSlots).ToArray();

            string layoutKey = species + "|" + string.Join(",", slots.Select(s => s?.Trim() ?? string.Empty));
            if (ReportedNonVanillaLayouts.Add(layoutKey))
            {
                LuaCsLogger.Log("[API C# Serveur] Inventaire de l'espece \"" + species + "\" modifie par un autre mod ("
                    + slots.Length + " emplacements au lieu de " + VanillaHumanSlotCount + ") : base vanilla remise dans l'ordre attendu, "
                    + otherModSlots.Count + " emplacement(s) de l'autre mod conserve(s) apres ceux d'API"
                    + (missing > 0 ? ", " + missing + " emplacement(s) vanilla absent(s) recree(s)." : "."));
            }
        }
    }
}

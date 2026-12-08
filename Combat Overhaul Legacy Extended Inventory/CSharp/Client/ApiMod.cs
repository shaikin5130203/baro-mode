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
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace ApiMod
{
    // ============================================================
    // ============================================================
    // API -- Mod C# : emplacements d'equipement dedies
    // ============================================================
    // Ajoute 5 emplacements dedies a la rangee d'equipement (Lunettes,
    // Ceinture, Arme dans le dos, Gilet, Dispositif lumineux) tout en
    // conservant integralement l'inventaire vanilla et l'ouverture des
    // sous-inventaires natifs (sacs a dos, ceintures, gilets, tenues)
    // au survol de la souris.
    // ============================================================
    partial class ApiCSharpMod : IAssemblyPlugin
    {
        private Harmony harmony;

        // Injectee automatiquement par LuaCs APRES la construction
        // (property injection LightInject, pas constructeur). Sert a
        // lire la touche de rechargement configurable (voir
        // OnLoadCompleted). IMPORTANT -- confirme via le code source
        // reel de ModConfigService.CreateConfigAsync : la presence d'un
        // ModConfig.xml pour un paquet remplace ENTIEREMENT (if/else, pas
        // additif) la decouverte par convention de dossier (CSharp/*,
        // Lua/Autorun/*...) -- il faut donc redeclarer explicitement le
        // dossier CSharp via <Assembly Folder="..." IsScript="true"> DANS
        // ModConfig.xml des qu'on y ajoute une entree <Config>, sinon la
        // compilation C# du mod entier est silencieusement sautee (voir
        // memoire feedback_barotrauma_luacs_modconfig_broke_mod).
        public Barotrauma.LuaCs.IConfigService ConfigService { get; set; }

        public void Initialize()
        {
            harmony = new Harmony("api.csharpmod");
            int patchedCount = 0;
            foreach (Type type in typeof(ApiCSharpMod).Assembly.GetTypes())
            {
                if (!Attribute.IsDefined(type, typeof(HarmonyPatch), false)) { continue; }
                try
                {
                    harmony.CreateClassProcessor(type).Patch();
                    patchedCount++;
                }
                catch (Exception ex)
                {
                    LuaCsLogger.LogError($"[API C#] Echec du patch {type.FullName} : {ex}");
                }
            }
            LuaCsLogger.Log($"[API C#] Mod charge ({patchedCount} patches appliques).");

            // Diagnostic : confirme que la reflexion vers le setter prive
            // de Inventory.IsMouseOnInventory a bien reussi (sinon
            // Patch_RefreshMouseOnInventory se desactive silencieusement).
            bool reflectionOk = Patch_RefreshMouseOnInventory.SetIsMouseOnInventoryMethod != null;
            LuaCsLogger.Log("[API C#] Patch_RefreshMouseOnInventory : reflexion OK = " + reflectionOk);
        }

        // Nom EXACT declare dans filelist.xml (<contentpackage name="...">)
        // -- seul moyen fiable de retrouver NOTRE PROPRE ContentPackage
        // parmi ContentPackageManager.AllPackages.
        private const string ModPackageName = "Combat Overhaul Legacy Extended Inventory";

        private static ContentPackage FindModPackage()
        {
            return ContentPackageManager.AllPackages
                .FirstOrDefault(p => string.Equals(p.Name?.Trim(), ModPackageName, StringComparison.OrdinalIgnoreCase))
                ?? ContentPackageManager.AllPackages
                    .FirstOrDefault(p => !string.IsNullOrEmpty(p.Dir)
                        && System.IO.File.Exists(System.IO.Path.Combine(p.Dir, "UI", "icon_belt.png")));
        }

        // Recupere une touche configurable declaree dans Config/Settings.xml
        // (Type="control") apres le chargement complet plutot que dans
        // Initialize(). Echec tolere sans planter -- le patch consommateur
        // retombe alors sur sa touche fixe d'origine (voir fallbackDesc
        // dans les logs). Reutilise pour ReloadKey et
        // FlashlightToggleKey (voir OnLoadCompleted).
        private void TryResolveKeySetting(string settingName, string fallbackDesc, Action<Barotrauma.LuaCs.Data.ISettingControl> onResolved)
        {
            try
            {
                if (!(ConfigService is Barotrauma.LuaCs.ILuaConfigService luaConfigService))
                {
                    LuaCsLogger.Log($"[API C#] ConfigService non injecte -- touche {settingName} fixee a {fallbackDesc}.");
                    return;
                }

                ContentPackage myPackage = FindModPackage();
                if (myPackage == null)
                {
                    LuaCsLogger.Log($"[API C#] Package introuvable -- touche {settingName} fixee a {fallbackDesc}.");
                    return;
                }

                if (luaConfigService.TryGetConfig<Barotrauma.LuaCs.Data.ISettingControl>(myPackage, settingName, out var setting))
                {
                    onResolved(setting);
                    LuaCsLogger.Log($"[API C#] Touche {settingName} configurable chargee.");
                }
                else
                {
                    LuaCsLogger.Log($"[API C#] Reglage {settingName} introuvable -- touche fixee a {fallbackDesc}.");
                }
            }
            catch (Exception ex)
            {
                LuaCsLogger.Log($"[API C#] Erreur touche {settingName} configurable (repli sur {fallbackDesc}) : {ex}");
            }
        }

        public void OnLoadCompleted()
        {
            TryResolveKeySetting("ReloadKey", "R", setting => ApiHelpers.ReloadKeySetting = setting);
            TryResolveKeySetting("FlashlightToggleKey", "F", setting => ApiHelpers.FlashlightToggleKeySetting = setting);

            // Icone fantome (rougeatre, transparente) affichee par le jeu
            // sur un emplacement vide -- CharacterInventory.LimbSlotIcons
            // est un dictionnaire PUBLIC consulte nativement pour ce rendu,
            // mais c'est un dictionnaire du JEU (pas le notre) : confirme
            // par l'utilisateur en jeu (icone lunettes correcte au premier
            // lancement solo, puis DEFINITIVEMENT remplacee par notre
            // propre icone casque des le premier passage en multijoueur --
            // y compris en revenant ensuite en solo dans le MEME
            // processus). Cause reelle : CharacterInventory.LimbSlotIcons
            // est une PROPRIETE a initialisation paresseuse (confirme via
            // Cecil, get_LimbSlotIcons) qui ne (re)construit le
            // dictionnaire QUE si le champ statique est encore null --
            // notre assembly, elle, PEUT etre rechargee en cours de
            // processus (ex: passage en multijoneur, "LuaCs unloaded/
            // running state entered" en console) sans que ce dictionnaire
            // du jeu ne soit jamais reinitialise. Des le deuxieme passage
            // de ce code, lire LimbSlotIcons[Head] renvoie donc NOTRE
            // PROPRE icone casque (ecrite au tout premier passage) au lieu
            // de la vraie icone vanilla -- plus aucun moyen de la
            // retrouver en la relisant, peu importe la mise en cache cote
            // assembly (elle aussi remise a zero au rechargement).
            //
            // Fix definitif : ne plus JAMAIS lire ce dictionnaire comme
            // source de verite -- reconstruire l'icone vanilla nous-memes,
            // directement, a partir de ses coordonnees reelles (confirmees
            // via Cecil sur get_LimbSlotIcons : InvSlotType.Head = valeur
            // 8, rectangle de base (896,128) dans le meme atlas, avec la
            // meme marge de 2px que toutes les icones voisines). Rend
            // l'operation entierement idempotente : le resultat est
            // identique peu importe combien de fois OnLoadCompleted
            // s'execute dans le processus.
            const int margin = 2;
            CharacterInventory.LimbSlotIcons[ApiHelpers.GlassesSlotType] =
                new Sprite("Content/UI/MainIconsAtlas.png", new Rectangle(896 + margin, 128 + margin, 128 - margin * 2, 128 - margin * 2));

            // Icone de casque : deja presente dans les fichiers du jeu
            // (MainIconsAtlas.png), juste a cote de celle de la tete (896
            // ci-dessus), mais jamais utilisee nulle part -- meme style,
            // meme marge (2px) que les icones voisines (Headset,
            // InnerClothes, Card...).
            CharacterInventory.LimbSlotIcons[InvSlotType.Head] =
                new Sprite("Content/UI/MainIconsAtlas.png", new Rectangle(768 + margin, 128 + margin, 128 - margin * 2, 128 - margin * 2));

            // Icones fantomes des trois nouveaux emplacements -- ces
            // concepts (gilet/ceinture/arme dans le dos) n'existent pas en
            // vanilla, donc aucune icone silhouette inutilisee du meme
            // style n'existait dans les fichiers du jeu (contrairement au
            // casque, qui reutilisait un doublon du meme concept "Tete").
            // On a donc dessine ces trois-la nous-memes (silhouette
            // blanche pleine sur fond transparent, meme poids visuel que
            // Headset/InnerClothes/Card/casque) -- le jeu les teinte en
            // rouge translucide comme les icones natives.
            //
            // Chemin resolu via ContentPackage.Dir (meme mecanisme que
            // TryResolveKeySetting juste au-dessus) -- PAS code en dur en
            // "LocalMods/API/..." : ce chemin n'existe que pour un
            // developpement local avec le mod pose directement dans
            // LocalMods. Une fois publie sur le Workshop, Steam installe
            // le contenu ailleurs, et ce chemin fixe ne pointe plus vers
            // rien ("Sprite ... not found" au premier test de la version
            // Workshop, confirme en jeu).
            string modDir = FindModPackage()?.Dir;
            if (modDir == null)
            {
                LuaCsLogger.Log("[API C#] Package introuvable -- icones fantomes des emplacements custom non chargees.");
            }
            else
            {
                CharacterInventory.LimbSlotIcons[ApiHelpers.BeltSlotType] =
                    new Sprite(modDir + "/UI/icon_belt.png", new Rectangle(0, 0, 128, 128));
                CharacterInventory.LimbSlotIcons[ApiHelpers.BackWeaponSlotType] =
                    new Sprite(modDir + "/UI/icon_backweapon.png", new Rectangle(0, 0, 128, 128));
                CharacterInventory.LimbSlotIcons[ApiHelpers.VestSlotType] =
                    new Sprite(modDir + "/UI/icon_vest.png", new Rectangle(0, 0, 128, 128));
                CharacterInventory.LimbSlotIcons[ApiHelpers.FlashlightSlotType] =
                    new Sprite(modDir + "/UI/icon_flashlight.png", new Rectangle(0, 0, 128, 128));
            }
        }

        public void PreInitPatching() { }

        public void Dispose()
        {
            harmony?.UnpatchSelf();
        }
    }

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

        public static bool SafeGetVisualSlot(Inventory inventory, int index, out VisualSlot slot)
        {
            slot = null;
            VisualSlot[] visualSlots = inventory?.visualSlots;
            if (visualSlots == null || index < 0 || index >= visualSlots.Length) { return false; }
            slot = visualSlots[index];
            return slot != null;
        }

        public static void RelocateItemSafely(Character character, Item item, bool createNetworkEvent = true)
        {
            if (character?.Inventory == null || item == null) { return; }
            CharacterInventory inventory = character.Inventory;
            if (TryPlaceInHeldContainer(character, item, createNetworkEvent)) { return; }
            if (TryPlaceInWornContainer(character, item, createNetworkEvent)) { return; }
            if (TryFindEmptySlot(inventory, item, character, InvSlotType.Any, createNetworkEvent)) { return; }
            if (createNetworkEvent || !(GameMain.NetworkMember?.IsClient == true))
            {
                item.Drop(character);
            }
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

        // Description d'un objet gere par un de nos trois nouveaux
        // emplacements. NativeWearableSlot = le type d'emplacement que le
        // composant Wearable de l'objet declare (Bag/OuterClothes pour
        // les objets qui en ont deja un nativement) -- utilise pour
        // "tricher" sur IsInLimbSlot et declencher son vrai Equip()
        // natif. Pour les objets sans Wearable natif (armes/outils/
        // instruments a deux mains), un Wearable synthetique (slots=
        // "Bag") est injecte a la volee la premiere fois (voir
        // EnsureSyntheticWearable) en reutilisant le sprite deja tenu en
        // main, pour que le meme pipeline natif s'applique.
        public class ManagedItemDef
        {
            public InvSlotType SlotType;
            public int SlotIndex;
            public InvSlotType NativeWearableSlot;

            // Reglages du Wearable synthetique (voir EnsureSyntheticWearable)
            // pour les objets sans Wearable natif. Laisser WornOriginX/Y a
            // null (par defaut) : ils sont alors calcules automatiquement
            // a partir des dimensions REELLES du sprite de l'objet, pour
            // reproduire le meme decalage visuel (calibre sur le canon a
            // harpon, confirme parfait en jeu) quelle que soit la taille
            // ou la forme du sprite -- necessaire pour rester compatible
            // avec des objets d'autres mods sans reglage manuel. Un objet
            // dont la forme est trop atypique pour que le calcul
            // automatique donne un bon resultat peut fixer une valeur ici
            // pour le forcer. WornRotation (90 = pointe vers le haut) et
            // le sens de WornOriginX/Y restent les memes qu'avant :
            // WornOriginX = decalage VERTICAL une fois tourne (plus petit
            // = plus haut), WornOriginY = decalage HORIZONTAL (plus grand
            // = plus loin derriere le dos). WornRotation a null (par
            // defaut) : calcule aussi automatiquement -- 90 (pointe vers
            // le haut) pour un sprite plus LARGE que HAUT comme une arme
            // (ex: canon a harpon, 181x39), 0 (inchange) pour un sprite
            // deja plus HAUT que large (ex: extincteur 64x128, guitare
            // 97x254 -- deja "debout" dans leur art d'origine, les
            // tourner de 90 les mettait de travers).
            public float? WornOriginX;
            public float? WornOriginY;
            public float? WornRotation;

            // Question utilisateur (l'installation vanilla + LuaCsForBarotrauma
            // seuls change-t-elle de comportement ?) qui a revele un vrai
            // risque de regression : le correctif d'echelle pour les armes
            // Tidebreaker Arsenals (voir plus bas, "scale"/"ignoreragdollscale")
            // modifie la formule de rendu pour TOUS les objets passant par
            // EnsureSyntheticWearable, y compris les identifiants vanilla deja
            // geres avant cette session. Verifie via le XML reel du jeu : sur
            // les 18 identifiants vanilla synthetiques, 10 ont scale=1 (le
            // nouveau calcul double alors leur taille affichee par rapport a
            // la version deja publiee) et 4 ont scale=0.5 (resultat identique
            // par coincidence). Les 4 restants (syringegun, ancientweapon deja
            // types au-dessus, guitar, accordion) partagent ce meme cas.
            // True sur ces 18 entrees UNIQUEMENT : reproduit exactement
            // l'ancien calcul (aucun attribut scale, facteur ragdoll 0.5
            // applique tel quel) -- "confirme parfait en jeu" avant cette
            // session, jamais retouche depuis. False (par defaut) pour tout
            // le reste, y compris les 19+262 armes ajoutees cette session.
            public bool PreserveOriginalWornScale;

            // A quel membre le Wearable synthetique s'attache, et sur
            // quel membre il base sa profondeur (attribut "depthlimb").
            // "Torso"/"Waist" par defaut (objets portes dans le dos) --
            // un objet cense apparaitre pres de la tete (ex: lampe
            // torche) doit redefinir WornLimb="Head". WornDepthLimb peut
            // etre laisse a null pour omettre l'attribut entierement (le
            // Wearable se rabat alors sur la profondeur de son propre
            // membre WornLimb).
            public string WornLimb = "Torso";
            public string WornDepthLimb = "Waist";

            // Pour un objet purement Holdable (ex: lampe torche) qui
            // declare deja nativement "Head" dans ses propres slots :
            // Holdable a SES PROPRES Equip()/Unequip() (Wearable et
            // Holdable derivent tous deux de Pickable), qui positionnent
            // et activent nativement l'objet pres du bon membre selon
            // IsInLimbSlot -- pas besoin d'un Wearable synthetique du
            // tout, juste de tricher sur IsInLimbSlot comme pour les 15
            // objets a Wearable natif (voir Patch_IsInLimbSlot_Managed).
            // NativeWearableSlot doit alors correspondre a l'emplacement
            // natif reel de l'objet (ex: InvSlotType.Head).
            public bool UseHoldableEquip;
        }

        public static readonly Dictionary<string, ManagedItemDef> ManagedItems = new Dictionary<string, ManagedItemDef>
        {
            // --- Ceinture (toolbelt/medicinebelt_tier1-3 ont un Wearable
            // natif slots="Bag" -- tier2/tier3 sont des variantes de
            // tier1, meme emplacement/capacite natifs) ---
            { "toolbelt", new ManagedItemDef { SlotType = BeltSlotType, SlotIndex = BeltSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "medicinebelt_tier1", new ManagedItemDef { SlotType = BeltSlotType, SlotIndex = BeltSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "medicinebelt_tier2", new ManagedItemDef { SlotType = BeltSlotType, SlotIndex = BeltSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "medicinebelt_tier3", new ManagedItemDef { SlotType = BeltSlotType, SlotIndex = BeltSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            // Demande joueur (mod Artifacts and Ruins Enhanced) : meme
            // Wearable natif slots="Bag" que le toolbelt ci-dessus --
            // meme redirection, pour pouvoir le porter en meme temps
            // qu'un vrai sac a dos plutot que de devoir choisir entre
            // les deux.
            { "artifacttransportcase", new ManagedItemDef { SlotType = BeltSlotType, SlotIndex = BeltSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            // 2026-09-15 -- Deep sea Warfare (mode PvP) : copies des ceintures
            // medicales vanilla, meme Wearable slots="Bag".
            { "basicmedicinebelt_tier1", new ManagedItemDef { SlotType = BeltSlotType, SlotIndex = BeltSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "basicmedicinebelt_tier2", new ManagedItemDef { SlotType = BeltSlotType, SlotIndex = BeltSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "basicmedicinebelt_tier3", new ManagedItemDef { SlotType = BeltSlotType, SlotIndex = BeltSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            // 2026-09-15 -- Arakneas : ceinture medicale (Wearable slots="Bag").
            { "arak_medicinebelt", new ManagedItemDef { SlotType = BeltSlotType, SlotIndex = BeltSlotIndex, NativeWearableSlot = InvSlotType.Bag } },

            // --- Armes dans le dos : celles qui ont un Wearable natif
            // slots="Bag" (affichage visuel natif possible) ---
            { "grenadelauncher", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "hmg", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "autoshotgun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "assaultrifle", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "riotshield", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "scrapcannon", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "nucleargun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "arcemitter", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },

            // --- Armes/outils/instruments dans le dos : AUCUN Wearable
            // natif dans le jeu de base -- un Wearable synthetique est
            // injecte a la volee (voir EnsureSyntheticWearable). ---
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

            // --- Compat Tidebreaker Arsenals (demande explicite de
            // l'utilisateur) : toutes ses armes, a feu comme de melee,
            // rangeables dans l'emplacement Arme dans le dos -- meme
            // traitement que ci-dessus, EnsureSyntheticWearable detecte
            // deja tout seul lesquelles n'ont aucun Wearable natif et
            // leur injecte un affichage synthetique, rien a auditer au
            // cas par cas. ---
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
            // Tactical_Pistol_ALB, Tactical_Machine_Pistol_ALB, TacticalMachete
            // et TacticalSword retires (demande explicite de l'utilisateur) :
            // uniquement a UNE main (slots="Any,RightHand,LeftHand", pas de
            // combo "+") -- aucune arme vanilla a une main n'est geree ici,
            // coherent de ne pas y deroger pour celles-ci non plus.
            { "Tactical_Magnum_ALB", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "TESTLMGgun", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "Chemrailtest", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "ATAS12_ALB", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "ATCS12_ALB", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "LeverAction_Shotgun_ALB", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            // WornRotation=-90 (demande explicite de l'utilisateur) :
            // premier essai a 180 confirme HORIZONTAL par l'utilisateur --
            // preuve que le sprite source est en realite plus LARGE que
            // HAUT (rotation automatique par defaut = 90, "pointe vers le
            // haut", 180 ne fait alors que le retourner a l'horizontale
            // au lieu de le mettre a la verticale). -90 (= 90 de plus que
            // l'auto) tourne a la verticale ET pointe vers le bas.
            { "TacticalGreatSword", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag, WornRotation = -90f } },
            { "TacticalGreatSwordCom", new ManagedItemDef { SlotType = BackWeaponSlotType, SlotIndex = BackWeaponSlotIndex, NativeWearableSlot = InvSlotType.Bag, WornRotation = -90f } },

            // Compat Enhanced Armaments (armes a deux mains, audit multi-mods).
            // 13 identifiants vanilla redefinis par ce mod avec les memes
            // identifiants (assaultrifle, autoshotgun, grenadelauncher,
            // handcannon, harpooncoilrifle, harpoongun, hmg, nucleargun, rifle,
            // shotgun, shotgununique, smg, smgunique) volontairement exclus --
            // deja geres par les entrees vanilla existantes ci-dessus, un doublon
            // de cle ferait planter le chargement du mode.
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

            // Compat Enhanced Armaments Fuel for the Fire Expansion. 7
            // identifiants exclus (trousse a outils, gantelets/mitaines deja
            // portables ailleurs, manuel de competence) -- techniquement
            // conformes a la regle (composant arme + deux mains) mais pas des
            // armements classiques a ranger dans le dos.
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

            // Compat T.S.M MISSIONS.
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

            // --- Gilet / protection balistique ---
            { "bandolier", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.Bag } },
            { "bodyarmor", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "safetyharness", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "makeshiftarmor", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "mudraptorshell", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "piratebodyarmor", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },

            // Compat Tidebreaker Arsenals (demande explicite de l'utilisateur) :
            // les 3 "Rigs" occupent nativement OuterClothes (meme
            // emplacement qu'une vraie combinaison de plongee) mais ne
            // fournissent ni oxygene ni protection de pression (verifie --
            // aucun tag diving, aucun StatusEffect OxygenAvailable) --
            // pure armure, exactement le meme cas que bodyarmor ci-dessus.
            { "AtlasHeavyVest", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "AtlasArmorRig", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "AtlasHeavyVestmk2", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },

            // Compat Enhanced Armaments (audit multi-mods, meme cas que les
            // Rigs Tidebreaker Arsenals ci-dessus : OuterClothes, aucun
            // tag diving, aucune source d'oxygene propre).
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

            // Compat Enhanced Armaments Fuel for the Fire Expansion.
            { "sgt_boarmorhvy", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "sgt_boarmorhaz", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "sgt_boarmorleg", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "sgt_boarmorsap", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            { "sgt_mercenaryarmor", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },
            // Audit 2026-09-13 : manteau blinde EAFE, OuterClothes sans tag
            // diving ni oxygene -- bloquait la combinaison de plongee.
            { "sgt_trenchcoat", new ManagedItemDef { SlotType = VestSlotType, SlotIndex = VestSlotIndex, NativeWearableSlot = InvSlotType.OuterClothes } },

            // Compat T.S.M MISSIONS. tsm_suecide_vest volontairement exclu
            // (slots="Any,OuterClothes+RightHand", category="Weapon" --
            // gilet piege/explosif tenu en main, pas une armure classique).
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

            // Compat T.S.M MISSIONS -- tenues OuterClothes taguees diving
            // mais sans source d'oxygene propre (probablement fournie par
            // un casque assorti) : redirigees vers le Gilet comme
            // n'importe quelle armure, exactement comme les Rigs
            // Tidebreaker Arsenals.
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

            // --- Dispositif lumineux (lampe torche) ---
            // Seul objet trouve : purement Holdable (pas de Wearable),
            // avec deja "Head" dans ses propres slots natifs -- Holdable a
            // ses PROPRES Equip()/Unequip() qui positionnent ET activent
            // (lumiere allumee/eteinte) l'objet pres de la tete des que le
            // jeu croit l'objet dans l'emplacement Tete. On utilise donc
            // UseHoldableEquip plutot qu'un Wearable synthetique -- le
            // rendu (taille, position) est alors 100% natif, identique a
            // l'emplacement Tete vanilla.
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

        // 17 des objets de "Armes dans le dos" (fusils, chalumeau,
        // guitare...) n'ont AUCUN composant Wearable dans le jeu de base
        // -- seulement une prise en main (Holdable), donc rien ne les
        // dessine "portes". Plutot que de modifier les fichiers XML du
        // jeu, on construit et on injecte a la volee (en memoire
        // seulement, jamais sur le disque) un composant Wearable
        // equivalent a celui d'un objet qui se porte deja correctement
        // dans le dos nativement (le sac a dos -- limb="Torso"
        // depthlimb="Waist"), en reutilisant simplement la texture/le
        // decoupage de sprite DEJA definis pour l'objet (celui utilise
        // en main). Une fois ce composant ajoute, Wearable.Equip()/
        // Unequip() (deja utilises pour les 15 autres objets geres)
        // fonctionnent exactement pareil, via le meme pipeline natif que
        // le jeu utilise pour tout le reste.
        private static readonly Dictionary<string, ContentXElement> SyntheticWearableElements = new Dictionary<string, ContentXElement>();

        // 2026-09-14 -- rapport Vortex (plantage serveur : arme Enhanced
        // Armaments mise dans le dos, ressortie, puis rechargee). Les
        // Wearable synthetiques n'existent QUE sur ce client : le serveur
        // et les autres clients ont un composant de moins sur l'objet. Or
        // Item.ClientEventWrite/ClientEventRead (client) et
        // Item.ServerEventRead/ServerEventWrite (serveur) encodent l'indice
        // du composant avec WriteRangedInteger(index, 0, components.Count - 1),
        // dont la largeur en bits depend du nombre de composants. Serveur a
        // 4 composants (cas de 39 armes dorsales EA sur 71, et du fusil
        // vanilla) : 2 bits ; client a 5 : 3 bits. Tout evenement de
        // composant ou de conteneur (recharger = chargeur pose dans
        // l'ItemContainer de l'arme) est alors lu de travers des deux cotes.
        // Liste par objet des composants synthetiques, masques pendant ces
        // deux methodes par Patch_ItemNetEvent_HideSyntheticComponents.
        public static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Item, List<ItemComponent>> SyntheticComponentsByItem =
            new System.Runtime.CompilerServices.ConditionalWeakTable<Item, List<ItemComponent>>();

        private static readonly FieldInfo ItemComponentsField = AccessTools.Field(typeof(Item), "components");

        // Retire temporairement de Item.components les composants ajoutes
        // par ce mod cote client seulement, en notant leur position pour
        // les remettre exactement au meme endroit. Retourne null s'il n'y a
        // rien a retirer (cas de l'immense majorite des objets).
        public static List<(int Index, ItemComponent Component)> DetachSyntheticComponents(Item item)
        {
            if (item == null || !SyntheticComponentsByItem.TryGetValue(item, out List<ItemComponent> synthetic) || synthetic.Count == 0) { return null; }
            if (!(ItemComponentsField?.GetValue(item) is List<ItemComponent> components)) { return null; }

            List<(int Index, ItemComponent Component)> removed = null;
            for (int i = components.Count - 1; i >= 0; i--)
            {
                if (!synthetic.Contains(components[i])) { continue; }
                removed ??= new List<(int, ItemComponent)>();
                removed.Add((i, components[i]));
                components.RemoveAt(i);
            }
            return removed;
        }

        public static void ReattachSyntheticComponents(Item item, List<(int Index, ItemComponent Component)> removed)
        {
            if (item == null || removed == null || removed.Count == 0) { return; }
            if (!(ItemComponentsField?.GetValue(item) is List<ItemComponent> components)) { return; }

            // "removed" est dans l'ordre decroissant des indices : on
            // reinsere dans l'ordre croissant pour retrouver chaque position.
            for (int i = removed.Count - 1; i >= 0; i--)
            {
                (int index, ItemComponent component) = removed[i];
                if (components.Contains(component)) { continue; }
                if (index <= components.Count) { components.Insert(index, component); }
                else { components.Add(component); }
            }
        }

        // Pickable.allowedSlots (prive, hérite par Holdable) est lu
        // directement par Holdable.Equip() via un acces de champ brut
        // (pas une propriete/methode) pour verifier que le type
        // d'emplacement ou l'objet se trouve ACTUELLEMENT correspond a
        // l'un des emplacements que l'objet declare nativement (XML
        // slots="..."). Comme c'est un acces de champ direct, Harmony ne
        // peut pas l'intercepter -- il faut modifier la LISTE elle-meme
        // par reflexion pour que nos emplacements geres (ex: Dispositif
        // lumineux) soient reconnus par le composant Holdable natif
        // (voir EnsureHoldableAcceptsManagedSlot).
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

        // Meme principe que EnsureHoldableAcceptsManagedSlot, mais generique
        // sur N'IMPORTE QUEL composant Pickable (donc aussi Wearable). Cause
        // racine du bug bandoliere+sac a dos : Pickable.OnPicked(Character,
        // bool, bool) -- la methode PARTAGEE par TOUS les composants
        // ramassables, appelee aussi bien par [E] (Holdable) que par
        // [Clic gauche] "Equiper" (Wearable, qui n'a pas de OnPicked a lui,
        // donc utilise directement celui-ci) -- lit `this.allowedSlots`
        // (le champ prive du composant EN TRAIN D'ETRE ramasse) pour
        // decider dans quel(s) emplacement(s) chercher une place libre.
        // C'est un acces de champ direct sur l'INSTANCE du composant, donc
        // completement invisible pour Patch_Item_AllowedSlots (qui ne
        // patche que l'agregat Item.AllowedSlots, jamais consulte ici).
        public static void EnsurePickableAcceptsManagedSlot(Pickable pickable, ManagedItemDef def)
        {
            if (pickable == null || PickableAllowedSlotsField == null) { return; }
            if (PickableAllowedSlotsField.GetValue(pickable) is List<InvSlotType> slots && !slots.Contains(def.SlotType))
            {
                slots.Add(def.SlotType);
            }
        }

        // --- Visibilite sous la combinaison de plongee -----------------
        // Vanilla masque par defaut TOUT WearableSprite porte des qu'un
        // "sprite masquant" (typiquement la combinaison de plongee, qui
        // declare hideotherwearables="true" sur ses sprites de membre)
        // est present sur le meme membre -- confirme via IL de
        // Limb.Draw : chaque WearableSprite dont CanBeHiddenByOtherWearables
        // vaut true (valeur par defaut) est purement et simplement exclu
        // de l'appel a DrawWearable. WearableSprite.CanBeHiddenByOtherWearables
        // a un setter PRIVE (le jeu ne s'attend pas a ce qu'un mod le
        // modifie a la volee) -- necessite donc la reflexion, comme pour
        // Pickable.allowedSlots plus haut.
        private static readonly PropertyInfo CanBeHiddenByOtherWearablesProp =
            typeof(WearableSprite).GetProperty("CanBeHiddenByOtherWearables", BindingFlags.Public | BindingFlags.Instance);

        // Wearable.wearableSprites (prive) : tableau des WearableSprite
        // du composant, construit une fois a l'initialisation depuis le
        // XML -- c'est sur CES instances (pas une copie) qu'il faut agir.
        private static readonly FieldInfo WearableSpritesField =
            typeof(Wearable).GetField("wearableSprites", BindingFlags.NonPublic | BindingFlags.Instance);

        // Emplacements dont le contenu doit rester visible malgre un
        // objet "masquant" (combinaison de plongee -- generique a TOUTE
        // variante, vanilla ou modee, puisqu'on ne teste jamais un
        // identifiant precis, seulement le flag hideotherwearables/
        // CanBeHiddenByOtherWearables lui-meme, partage aussi par
        // certaines tenues de metier) : Sac a dos/Arme dans le dos
        // (natifs ou geres selon le cas) + Lunettes/Ceinture/Gilet (nos
        // emplacements geres). Seul le CONTENU de ces emplacements est
        // concerne, pas l'emplacement Combinaison lui-meme.
        //
        // Tete (Casque/chapeaux) volontairement EXCLU (demande explicite
        // de l'utilisateur, apres test) : certains casques/chapeaux
        // depassent visuellement de la combinaison. Ne plus figurer dans
        // cette liste == retour au comportement vanilla d'origine pour ce
        // seul emplacement (masque normalement par la combinaison, via
        // CanBeHiddenByOtherWearables/le decoupage alpha, tous deux
        // laisses intacts pour Tete puisque plus jamais court-circuites).
        private static readonly InvSlotType[] DivingSuitAlwaysVisibleSlots =
        {
            InvSlotType.Bag, GlassesSlotType, BeltSlotType, VestSlotType, BackWeaponSlotType
        };

        // FIN DE L'HISTORIQUE DE FORCAGE DE PROFONDEUR (v1 a v14) : toutes
        // les tentatives (Sprite.Depth brut, valeur absolue, delta relatif
        // a diverses magnitudes, retri au moment de l'equipement, retri en
        // continu chaque image) ont fini par produire un residu incorrect
        // dans un sens ou l'autre (devant le bras, derriere la tete...).
        // Decision explicite de l'utilisateur : abandonner totalement
        // l'exigence d'ordre devant/derriere par rapport a la combinaison
        // -- l'unique exigence desormais est que ces emplacements restent
        // simplement VISIBLES (non masques), sans aucune contrainte sur
        // leur profondeur relative. Voir ApplyDivingSuitVisibilityOverride/
        // ShouldSkipDivingSuitAlphaClip ci-dessous, qui restent les SEULS
        // mecanismes actifs pour cette fonctionnalite.

        // Emplacement(s) actuellement occupes par cet objet qui font
        // partie de DivingSuitAlwaysVisibleSlots, le cas echeant (premier
        // trouve). Utilise par ApplyDivingSuitVisibilityOverride et
        // ShouldSkipDivingSuitAlphaClip ci-dessous.
        private static InvSlotType? FindDivingSuitManagedSlot(Item item, Character character)
        {
            if (item == null || character?.Inventory == null) { return null; }
            List<int> indices = character.Inventory.FindIndices(item);
            if (indices == null || indices.Count == 0) { return null; }

            InvSlotType[] slotTypes = character.Inventory.SlotTypes;
            foreach (int idx in indices)
            {
                if (idx < 0 || idx >= slotTypes.Length) { continue; }
                if (Array.IndexOf(DivingSuitAlwaysVisibleSlots, slotTypes[idx]) >= 0)
                {
                    return slotTypes[idx];
                }
            }
            return null;
        }

        public static void ApplyDivingSuitVisibilityOverride(Wearable wearable, Character character)
        {
            Item item = wearable?.Item;
            if (wearable == null || item == null) { return; }
            if (CanBeHiddenByOtherWearablesProp == null || WearableSpritesField == null) { return; }

            if (FindDivingSuitManagedSlot(item, character) == null) { return; }

            if (!(WearableSpritesField.GetValue(wearable) is WearableSprite[] sprites)) { return; }
            foreach (WearableSprite sprite in sprites)
            {
                CanBeHiddenByOtherWearablesProp.SetValue(sprite, false);
            }
        }

        // Residu cosmetique constate en jeu (jamais une invisibilite --
        // CanBeHiddenByOtherWearables=false et le contournement du
        // decoupage alpha restent actifs en permanence, voir plus haut) :
        // si le Gilet est deja porte AVANT que la combinaison ne le soit,
        // il peut apparaitre temporairement derriere elle jusqu'a un
        // retrait/remise manuel. Cause : Wearable.Equip() ne retrie
        // Limb.WearingItems/OtherWearables QUE la toute premiere fois
        // qu'un sprite donne rejoint la liste (confirme via IL plus tot
        // dans cette investigation) -- le retrait/remise manuel refait
        // simplement rejoindre le Gilet a la liste, ce qui redeclenche un
        // tri frais maintenant que la combinaison y figure deja. Fix :
        // automatiser exactement ce geste manuel -- des que la
        // combinaison (ou equivalent) vient d'etre equipee, on retire de
        // force le(s) WearableSprite du Gilet actuellement porte de ces
        // listes ; Patch_ManagedItemVisualSync (deja actif chaque image)
        // le fait alors rejoindre naturellement au prochain passage,
        // provoquant le meme tri frais que le geste manuel -- sans jamais
        // imposer de valeur de profondeur (contrairement a l'ancien
        // mecanisme v1-v14, abandonne). Scope volontairement limite au
        // SEUL Gilet, a la demande explicite de l'utilisateur.
        public static void RefreshVestSortWhenSuitJustEquipped(Wearable wearable, Character character)
        {
            if (WearableSpritesField == null || character?.Inventory == null) { return; }
            if (!(WearableSpritesField.GetValue(wearable) is WearableSprite[] justEquippedSprites)) { return; }

            bool isHidingItem = false;
            foreach (WearableSprite s in justEquippedSprites)
            {
                if (s != null && s.HideOtherWearables) { isHidingItem = true; break; }
            }
            if (!isHidingItem) { return; }

            if (!TryFindSlotIndex(character.Inventory, VestSlotType, out int vestSlotIndex)) { return; }
            Item vestItem = SafeGetItemAt(character.Inventory, vestSlotIndex);
            Wearable vestWearable = vestItem?.GetComponent<Wearable>();
            if (vestWearable == null || vestWearable == wearable) { return; }
            if (!(WearableSpritesField.GetValue(vestWearable) is WearableSprite[] vestSprites)) { return; }

            Limb[] limbs = character.AnimController?.Limbs;
            if (limbs == null) { return; }
            foreach (Limb limb in limbs)
            {
                foreach (WearableSprite vestSprite in vestSprites)
                {
                    limb.WearingItems?.Remove(vestSprite);
                    limb.OtherWearables?.Remove(vestSprite);
                }
            }
            // 2026-09-14 -- rapport Manger ("ca arrive quand ils enfilent une
            // combinaison de plongee") : on retirait les sprites du gilet en
            // comptant sur un reequipement ulterieur, qui n arrivait jamais pour
            // un bot en 2.0.2 : le gilet disparaissait et ne protegeait plus. On
            // le reequipe tout de suite, avec le meme tri frais. Pas de boucle :
            // l Equip du gilet revient ici avec vestWearable == wearable.
            vestWearable.Equip(character);
        }

        // Mecanisme SEPARE de CanBeHiddenByOtherWearables/du masquage
        // "dur" (voir plus haut) : Limb.DrawWearable appelle TOUJOURS
        // ApplyAlphaClip des qu'un sprite masquant (ex: la combinaison)
        // existe sur le membre, quel que soit CanBeHiddenByOtherWearables
        // -- confirme via IL (le test qui declenche l'appel ne verifie
        // que "existe-t-il un sprite masquant" et "ce n'est pas lui-meme",
        // jamais CanBeHiddenByOtherWearables). ApplyAlphaClip utilise un
        // shader ("Effects/wearableclip", binaire compile -- logique
        // exacte non lisible via Cecil) qui decoupe visuellement l'objet
        // selon la silhouette du sprite masquant. Constate en jeu :
        // Ceinture/Gilet devenaient totalement invisibles sous la
        // combinaison malgre CanBeHiddenByOtherWearables=false -- ce
        // decoupage etait la vraie cause, jamais neutralisee jusqu'ici.
        // Fix : empecher purement et simplement l'appel pour nos objets
        // cibles (voir Patch_DivingSuitSkipAlphaClip), plutot que
        // d'essayer de deviner/contourner ce que fait le shader.
        public static bool ShouldSkipDivingSuitAlphaClip(WearableSprite sprite)
        {
            Wearable component = sprite?.WearableComponent;
            Character character = sprite?.Picker;
            Item item = component?.Item;
            if (item == null || character == null) { return false; }
            return FindDivingSuitManagedSlot(item, character) != null;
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

                // Rotation automatique selon la forme du sprite : un objet
                // plus LARGE que HAUT (ex: canon a harpon, 181x39) est
                // dessine "a plat" en main et doit tourner de 90 pour
                // pointer vers le haut une fois porte. Un objet DEJA plus
                // HAUT que large (ex: extincteur 64x128, guitare 97x254)
                // est deja "debout" dans son art d'origine -- le tourner
                // de 90 le mettait de travers/a l'horizontale (bug
                // constate en jeu) ; on le laisse donc a 0.
                bool isWiderThanTall = rect.Width > rect.Height;
                float autoRotation = isWiderThanTall ? 90f : 0f;
                float rotation = def.WornRotation ?? autoRotation;

                // Rapport de bug joueur (epees Tidebreaker Arsenals,
                // WornRotation force a -90 au lieu de l'automatique 90
                // pour les mettre pointe vers le bas) : l'epee se
                // retrouvait devant le personnage au lieu de derriere --
                // TargetVerticalShift/TargetHorizontalShift ci-dessous
                // sont calibres pour l'orientation AUTOMATIQUE precise
                // (90 si plus large que haut, 0 sinon). Un WornRotation
                // impose qui est l'oppose EXACT (demi-tour, 180 de plus)
                // de cette orientation automatique inverse
                // mathematiquement le vecteur de decalage local sur les
                // DEUX axes -- equivalent a symetriser origine autour de
                // 0.5 des deux cotes. mirrorSign vaut donc -1 dans ce cas
                // precis (et seulement celui-la), +1 sinon (comportement
                // inchange pour tous les objets deja geres).
                float rotationDelta = ((rotation - autoRotation) % 360f + 360f) % 360f;
                float mirrorSign = Math.Abs(rotationDelta - 180f) < 0.01f ? -1f : 1f;

                // origin decale (comme le sac a dos, origin="1.1,0.5") au
                // lieu du centre "0.5,0.5" : sans ca, le sprite est
                // dessine pile centre sur le torse et reste cache
                // derriere le personnage. Avec une rotation de 90,
                // l'origine X controle le decalage VERTICAL et l'origine
                // Y l'HORIZONTAL (axes echanges par la rotation) ; a
                // rotation 0, c'est l'inverse -- origine X = horizontal,
                // origine Y = vertical directement. Un canon a harpon
                // (rotation 90) a ete regle manuellement en jeu jusqu'a un
                // resultat parfait : ~18 unites vers le haut, ~10 vers
                // l'arriere. Plutot que de figer une fraction fixe (qui
                // donnait un decalage ENORME et incoherent sur un objet a
                // la forme tres differente, comme la guitare bien plus
                // haute que large), on recalcule la fraction necessaire
                // pour obtenir CE MEME decalage en unites de jeu a partir
                // des dimensions reelles (mises a l'echelle) du sprite de
                // CHAQUE objet -- ce qui generalise automatiquement, y
                // compris a des objets d'autres mods. Les deux branches
                // (rotation=90 sur le canon a harpon, rotation=0 sur
                // l'extincteur et la guitare) ont ete confirmees parfaites
                // en jeu.
                const float TargetVerticalShift = 18f;
                const float TargetHorizontalShift = 10f;
                // Confirme en jeu sur l'extincteur/la guitare (hauteur et
                // orientation parfaites, mais trop entres dans le
                // personnage horizontalement) -- decalage plus fort que
                // celui du canon a harpon pour ce cas precis (rotation=0).
                const float TargetHorizontalShiftUpright = 20f;
                float effWidth = rect.Width * item.Scale;
                float effHeight = rect.Height * item.Scale;
                float originX, originY;
                if (isWiderThanTall)
                {
                    originX = def.WornOriginX ?? (effWidth > 0.01f ? 0.5f - mirrorSign * TargetVerticalShift / effWidth : 0.5f);
                    originY = def.WornOriginY ?? (effHeight > 0.01f ? 0.5f + mirrorSign * TargetHorizontalShift / effHeight : 0.5f);
                }
                else
                {
                    originX = def.WornOriginX ?? (effWidth > 0.01f ? 0.5f + mirrorSign * TargetHorizontalShiftUpright / effWidth : 0.5f);
                    originY = def.WornOriginY ?? (effHeight > 0.01f ? 0.5f + mirrorSign * TargetVerticalShift / effHeight : 0.5f);
                }
                string origin = $"{originX.ToString(System.Globalization.CultureInfo.InvariantCulture)},{originY.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
                // Rapport de bug joueur (armes Tidebreaker Arsenals
                // affichees enormes dans le dos, orientation parfaite) :
                // confirme via Cecil (WearableSprite.Init) que l'attribut
                // XML "scale" (facteur PROPRE a chaque objet, ex: 0.115
                // pour l'EXO-Pack, 0.33 pour un fusil) est totalement
                // distinct de "inherittexturescale". Sans lui, le sprite
                // se dessinait a sa taille pixel brute (scale=1 par
                // defaut) -- jamais remarque avec les objets vanilla
                // geres jusqu'ici (rifle, harpoongun, guitare...) car ils
                // ont tous scale=1 nativement.
                //
                // PREMIER essai (scale=item.Scale seul) confirme TROP
                // PETIT par l'utilisateur -- retrace via Cecil
                // (Limb.CalculateDrawParameters) : le multiplicateur
                // final au dessin est WearableSprite.Scale x TextureScale
                // x LimbParams.Scale x RagdollParams.LimbScale, et ce
                // DERNIER facteur vaut 0.5 pour le ragdoll humain standard
                // (confirme dans Content/Characters/Human/Ragdolls/
                // HumanDefaultRagdoll.xml, LimbScale="0.5") -- totalement
                // absent du rendu "en main" (Item.Draw utilise
                // MapEntity.Scale = item.Scale directement, sans ce
                // facteur ragdoll). D'ou scale=item.Scale donnant la
                // MOITIE de la taille "en main" au lieu de l'egaler.
                // ignoreragdollscale="true" exclut ce facteur -- ne
                // depend donc pas de connaitre 0.5 en dur, fonctionne
                // aussi pour un ragdoll non standard (modde).
                // PreserveOriginalWornScale : reproduit l'ancien rendu (aucun
                // attribut scale, ragdoll 0.5 applique tel quel) pour les 18
                // identifiants vanilla synthetiques -- voir ManagedItemDef.
                // PreserveOriginalWornScale pour le detail du risque de
                // regression evite ici.
                XElement spriteElement = new XElement("sprite",
                    new XAttribute("texture", texturePath),
                    new XAttribute("sourcerect", $"{rect.X},{rect.Y},{rect.Width},{rect.Height}"),
                    new XAttribute("limb", def.WornLimb),
                    // XElement ignore silencieusement un argument null --
                    // WornDepthLimb=null omet donc l'attribut entierement.
                    string.IsNullOrEmpty(def.WornDepthLimb) ? null : new XAttribute("depthlimb", def.WornDepthLimb),
                    new XAttribute("origin", origin),
                    new XAttribute("rotation", rotation.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                    def.PreserveOriginalWornScale ? null : new XAttribute("scale", item.Scale.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                    new XAttribute("inherittexturescale", "true"),
                    def.PreserveOriginalWornScale ? null : new XAttribute("ignoreragdollscale", "true"));
                // slots="Bag" -- meme choix que le sac a dos (notre
                // reference) et que 8 des 15 autres objets geres deja
                // fonctionnels (ceinture-outil, bandouliere...). "Any"
                // entrait en conflit avec le Holdable de l'objet (aussi
                // derive de Pickable, qui declare deja "Any,RightHand,
                // LeftHand") -- deux composants Pickable en concurrence
                // sur le meme emplacement natif faisait disparaitre
                // l'objet. slots="" (aucun) a aussi ete tente, mais un
                // Wearable sans le moindre emplacement valide semble
                // egalement pousser le jeu a le nettoyer. "Bag" est
                // neutre : ces 17 objets ne declarent jamais "Bag" dans
                // leur propre Holdable.
                XElement wearableElement = new XElement("Wearable",
                    new XAttribute("slots", "Bag"),
                    spriteElement);

                contentElement = new ContentXElement(item.Prefab.ConfigElement.ContentPackage, wearableElement);
                SyntheticWearableElements[id] = contentElement;
            }

            try
            {
                Wearable syntheticWearable = new Wearable(item, contentElement);
                item.AddComponent(syntheticWearable);
                SyntheticComponentsByItem.GetOrCreateValue(item).Add(syntheticWearable);
            }
            catch (Exception ex)
            {
                LuaCsLogger.Log($"[API] Echec injection Wearable synthetique pour {id} : {ex}");
            }
        }

        public static bool IsManagedSlotType(InvSlotType type)
        {
            return type == GlassesSlotType || type == BeltSlotType || type == BackWeaponSlotType
                || type == VestSlotType || type == FlashlightSlotType;
        }

        private static readonly InvSlotType[] VanillaEquipmentRowTypes =
        {
            InvSlotType.Card, InvSlotType.Head, InvSlotType.InnerClothes, InvSlotType.OuterClothes,
            InvSlotType.Headset, InvSlotType.Bag
        };

        // Comme IsManagedSlotType, mais reconnait EN PLUS : les 6 types
        // vanilla de la rangee d'equipement des que l'inventaire concerne
        // est en mode Gauche/Droite (voir TryGetDualLayoutEquipmentPosition),
        // et la barre de raccourcis (Any) EN PERMANENCE -- que ce soit en
        // mode Gauche/Droite (TryGetDualLayoutHotbarPosition) ou en mode
        // Default mono-personnage (TryGetSingleCharacterHotbarPosition,
        // decalage pour degager la zone de chat). Indispensable des qu'on
        // repositionne un type de slot : sinon sa position redessinee ne
        // correspondrait plus a sa zone cliquable (survol souris, glisser-
        // depose, clic), recreant exactement le meme genre de decalage
        // que celui deja corrige pour nos propres emplacements geres.
        public static bool RequiresCustomPositioning(CharacterInventory inventory, InvSlotType type)
        {
            if (IsManagedSlotType(type)) { return true; }
            if (type == InvSlotType.Any) { return true; }
            // Main gauche/droite : CharacterInventory.HideSlot les masque en
            // PERMANENCE (confirme par diagnostic -- meme pour un objet a
            // deux mains sans emplacement Any), donc UpdateSlot/DrawSlot ne
            // sont jamais appeles pour ces index -- Patch_HandSlotPositionSync
            // ecrit directement Rect/InteractRect a chaque frame pour
            // compenser. Reconnu ici pour que les consommateurs qui
            // n'utilisent PAS HideSlot (glisser-depose, curseur souris,
            // detection souris-sur-inventaire) trouvent quand meme la bonne
            // zone cliquable a la nouvelle position.
            if (type == InvSlotType.LeftHand || type == InvSlotType.RightHand) { return true; }
            if (inventory.CurrentLayout != CharacterInventory.Layout.Default
                && Array.IndexOf(VanillaEquipmentRowTypes, type) >= 0)
            {
                return true;
            }
            return false;
        }

        // 2026-09-13 -- rapport George9890 (2026-09-04, editeur de
        // sous-marin : "il selectionne l'element au-dessus du curseur").
        // Confirme sur la source du jeu : l'editeur cree un personnage
        // FACTICE assigne a Character.Controlled
        // (SubEditorScreen.CreateDummyCharacter) et appelle CharacterHUD.Update
        // pour lui a chaque image. Nos correctifs souris/position
        // d'inventaire y tournaient donc aussi, alors que vanilla ignore
        // volontairement cet inventaire hors mode cablage
        // (Inventory.DetermineMouseOnInventory, isSubEditor) et place lui-meme
        // ses emplacements en haut du menu des entites. Nos zones invisibles
        // y faisaient croire que la souris etait sur un inventaire : le menu
        // laissait passer le clic, qui selectionnait l'entite du monde situee
        // DERRIERE lui. Le mode test passe par GameScreen : non concerne.
        public static bool IsSubEditorOutsideWiringMode()
        {
            return Screen.Selected is SubEditorScreen editor && !editor.WiringMode;
        }

        // Les emplacements geres peuvent etre visibles a l'ecran sur DEUX
        // inventaires en meme temps -- le notre (Character.Controlled) et
        // celui d'un allie qu'on saisit ou qu'on soigne (CharacterHealth.
        // OpenHealthWindow / Character.SelectedCharacter). Les tests de
        // position de souris (glisser-depose, curseur, fermeture de
        // fenetre) doivent verifier les DEUX, sinon interagir avec les
        // emplacements geres d'un allie affiche (ex: deposer un objet dans
        // son Gilet) reste bloque alors que ceux-ci sont bel et bien
        // dessines a l'ecran.
        public static IEnumerable<Character> GetDisplayedCharacters()
        {
            Character controlled = Character.Controlled;
            if (controlled?.Inventory != null) { yield return controlled; }

            Character other = CharacterHealth.OpenHealthWindow?.Character ?? controlled?.SelectedCharacter;
            // 2026-09-13 -- meme regle que vanilla (CharacterHUD.Update/Draw) :
            // un inventaire prive (joueur conscient en multijoueur) n'est ni
            // dessine ni cible de glisser-deposer ou de survol. Sans ce
            // filtre, les rangees de la personne gardaient des zones de
            // depot invisibles a leur derniere position connue.
            if (other != null && other != controlled && other.Inventory != null
                && controlled != null && other.IsInventoryAccessibleTo(controlled))
            {
                yield return other;
            }
        }

        // Pose/leve autour de Inventory.ApplyReceivedState (voir
        // Patch_ApplyReceivedState_ReentranceFlag) : cette methode
        // reconstruit le contenu emplacement par emplacement en partant de
        // l'indice le plus haut et en descendant. Comme pour la sauvegarde,
        // on conserve le drapeau pendant la restauration d'etat recu.
        public static bool IsRestoringInventory;

        // Touche de rechargement automatique configurable -- remplie par
        // ApiCSharpMod.TryResolveReloadKeySetting (OnLoadCompleted), null
        // tant que non chargee ou en cas d'echec (Patch_AutoReloadKey
        // retombe alors sur R fixe).
        public static Barotrauma.LuaCs.Data.ISettingControl ReloadKeySetting;

        // Touche configurable pour basculer l'etat allume/eteint de la
        // lampe torche -- meme mecanisme que ReloadKeySetting (voir
        // ApiCSharpMod.TryResolveReloadKeySetting), repli sur F fixe
        // si non chargee.
        public static Barotrauma.LuaCs.Data.ISettingControl FlashlightToggleKeySetting;

        // Interrupteur GLOBAL unique (pas par objet) : le joueur ne
        // controle qu'UN SEUL etat allume/eteint voulu, partage par
        // TOUTES les lampes torches actuellement "en jeu" (emplacement
        // dedie, tenue directement en main, ou montee sur une arme
        // tenue en main) -- elles s'allument/s'eteignent ensemble, sans
        // decalage, y compris une lampe qui vient tout juste d'entrer
        // en jeu (elle adopte immediatement l'etat courant au lieu de
        // demarrer eteinte independamment). Bascule par Patch_
        // FlashlightToggleKey ; applique en continu par Patch_
        // FlashlightEnforceStateEveryFrame et Patch_
        // FlashlightSuppressDrainWhenOff, tous deux filtres par
        // IsFlashlightCurrentlyInPlay pour ne jamais affecter une lampe
        // qui n'est PAS actuellement portee par le joueur (rangee dans
        // un sac, au sol, tenue par un PNJ...).
        //
        // 2026-09-13 -- ALLUME par defaut (rapport 萌萌の小兔子 : "la
        // lampe torche n'eclaire plus, la lumiere revient en desactivant
        // le mod"). Le jeu de base n'a AUCUN interrupteur de lampe
        // torche (tools.xml : LightComponent IsOn="true", actif des que
        // la lampe est tenue et la pile chargee). Demarrer eteint
        // obligeait donc tout joueur a connaitre notre touche dediee
        // pour avoir de la lumiere -- et si cette touche etait deja prise
        // par un autre mod, la lampe restait eteinte pour de bon.
        public static bool FlashlightMasterOn = true;

        // Toute lampe torche geree actuellement "en jeu" pour ce
        // personnage : dans l'emplacement dedie, tenue directement en
        // main (Holdable normal, slots natifs Any/RightHand/LeftHand),
        // OU montee dans le sous-inventaire d'une arme tenue en main
        // (fusil harpon, pistolet, mitraillette, HMG, fusil a pompe --
        // voir <Containable items="flashlight" .../> dans weapons.xml).
        public static IEnumerable<Item> GetAllFlashlightsInPlay(Character character)
        {
            if (character?.Inventory == null) { yield break; }

            if (TryFindSlotIndex(character.Inventory, FlashlightSlotType, out int flashlightSlotIndex))
            {
                Item slotItem = SafeGetItemAt(character.Inventory, flashlightSlotIndex);
                if (slotItem != null && TryGetManagedItem(slotItem, out var slotDef) && slotDef.SlotType == FlashlightSlotType)
                {
                    yield return slotItem;
                }
            }

            foreach (Item held in character.HeldItems)
            {
                if (TryGetManagedItem(held, out var heldDef) && heldDef.SlotType == FlashlightSlotType)
                {
                    yield return held;
                }
                if (held?.OwnInventory == null) { continue; }
                foreach (Item contained in held.OwnInventory.AllItems)
                {
                    if (TryGetManagedItem(contained, out var containedDef) && containedDef.SlotType == FlashlightSlotType)
                    {
                        yield return contained;
                    }
                }
            }
        }

        // 2026-09-13 -- etat voulu d'une lampe torche geree, pour N'IMPORTE
        // QUEL porteur. Avant, les deux patches d'application ne testaient
        // que Character.Controlled : toute lampe tenue par quelqu'un
        // d'autre etait donc forcee ETEINTE sur notre ecran. Consequences
        // decouvertes en analysant le rapport de 萌萌の小兔子 : les lampes
        // des BOTS ne s'allumaient jamais, et en multijoueur chaque joueur
        // voyait les lampes des autres eteintes.
        //
        // Regle : on retrouve le vrai porteur (inventaire racine, meme API
        // que LightComponent.Update vanilla). Une lampe "en jeu" pour son
        // porteur s'allume comme dans le jeu de base ; l'interrupteur
        // global (FlashlightMasterOn, touche dediee) ne s'applique qu'aux
        // lampes du personnage CONTROLE, le seul dont on connait le choix.
        // Limite connue : en multijoueur, si un autre joueur eteint sa
        // lampe avec la touche, les autres la voient encore allumee
        // (l'interrupteur n'est pas synchronise) -- toujours mieux que
        // l'ancien comportement ou elle paraissait eteinte en permanence.
        public static bool ShouldFlashlightBeOn(Item item)
        {
            Character owner = item?.GetRootInventoryOwner() as Character;
            if (owner == null || owner.Removed) { return false; }
            if (!IsFlashlightCurrentlyInPlay(owner, item)) { return false; }
            return owner != Character.Controlled || FlashlightMasterOn;
        }

        public static bool IsFlashlightCurrentlyInPlay(Character character, Item item)
        {
            if (character?.Inventory == null || item == null) { return false; }

            if (TryFindSlotIndex(character.Inventory, FlashlightSlotType, out int flashlightSlotIndex)
                && SafeGetItemAt(character.Inventory, flashlightSlotIndex) == item
                && TryGetManagedItem(item, out var slotDef) && slotDef.SlotType == FlashlightSlotType)
            {
                return true;
            }

            foreach (Item held in character.HeldItems)
            {
                if (held == item)
                {
                    if (TryGetManagedItem(held, out var heldDef) && heldDef.SlotType == FlashlightSlotType) { return true; }
                }
                if (held?.OwnInventory == null) { continue; }
                foreach (Item contained in held.OwnInventory.AllItems)
                {
                    if (contained == item && TryGetManagedItem(contained, out var containedDef) && containedDef.SlotType == FlashlightSlotType)
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        // Position cible pour l'indicateur repositionne : au-dessus de
        // l'emplacement 1 (Main gauche) ou 2 (Main droite) de la barre de
        // raccourcis, avec une marge verticale suffisante pour ne pas
        // chevaucher un sous-inventaire ouvert (pipe, revolver...). Se cale
        // sur la position REELLE (deja decalee par TryGetSingleCharacter
        // HotbarPosition) plutot que sur une valeur devinee, pour rester
        // coherent si cette position venait encore a changer.
        private const int HandIndicatorGapAboveHotbar = 135;

        public static bool TryGetHandIndicatorTargetPos(CharacterInventory inventory, bool isLeftHand, out Vector2 targetPos)
        {
            targetPos = default;
            if (inventory?.visualSlots == null || inventory.SlotTypes == null) { return false; }

            InvSlotType[] slotTypes = inventory.SlotTypes;
            int count = Math.Min(inventory.Capacity, slotTypes.Length);
            int rank = 0;
            int wantedRank = isLeftHand ? 0 : 1;
            int found = -1;
            for (int i = 0; i < count; i++)
            {
                if (slotTypes[i] != InvSlotType.Any) { continue; }
                if (rank == wantedRank) { found = i; break; }
                rank++;
            }
            if (!SafeGetVisualSlot(inventory, found, out VisualSlot slot)) { return false; }

            targetPos = new Vector2(slot.Rect.Center.X, slot.Rect.Y - HandIndicatorGapAboveHotbar);
            return true;
        }

        // Variante pour le pipeline TryGetTargetRect/ApplyTargetPosition :
        // meme ancre que TryGetHandIndicatorTargetPos, mais exprimee comme
        // le coin haut-gauche d'un rectangle de la taille NATIVE de
        // l'emplacement Main gauche/droite (handSlot), pour que le rectangle
        // final (assemble par TryGetTargetRect a partir de ce point) soit
        // centre horizontalement et cale par le haut sur l'ancre.
        public static bool TryGetHandSlotTargetLocation(CharacterInventory inventory, VisualSlot handSlot, bool isLeftHand, out Point targetLocation)
        {
            targetLocation = default;
            if (handSlot == null) { return false; }
            if (!TryGetHandIndicatorTargetPos(inventory, isLeftHand, out Vector2 anchor)) { return false; }

            targetLocation = new Point((int)(anchor.X - handSlot.Rect.Width / 2f), (int)anchor.Y);
            return true;
        }

        // Rechargement automatique (touche R, fixe pour l'instant -- un
        // panneau d'options pour la rendre configurable viendra plus
        // tard). On cherche, parmi les objets tenus en main, le premier
        // dont un composant ItemContainer a QuickUseMovesItemsInside=true
        // -- c'est exactement le signal que le jeu utilise lui-meme
        // (CharacterInventory.GetQuickUseAction) pour distinguer un
        // "emplacement de rechargement" (munitions, batterie, bonbonne...)
        // d'un simple emplacement d'accessoire. Une fois la cible trouvee,
        // on cherche un objet compatible dans l'ordre demande : main
        // (objets tenus + contenu d'un conteneur tenu dans l'autre main),
        // puis barre de raccourcis, puis notre inventaire unifie.
        // Inventory.TryPutItem valide deja lui-meme la compatibilite
        // (Containable) et effectue le deplacement -- pas besoin de
        // reimplementer la correspondance de tags a la main.
        public static void TryAutoReload(Character character)
        {
            if (character?.Inventory == null || character.Removed || character.IsDead || character.IsUnconscious) { return; }

            Item targetHeldItem = null;
            ItemInventory targetInventory = null;
            foreach (Item held in character.HeldItems)
            {
                ItemContainer container = held?.GetComponent<ItemContainer>();
                if (container == null || !container.QuickUseMovesItemsInside) { continue; }
                targetHeldItem = held;
                targetInventory = held.OwnInventory;
                break;
            }
            if (targetHeldItem == null || targetInventory == null || targetHeldItem.NonInteractable) { return; }

            // Plafond de 16 passes par appui pour eviter un flot de paquets reseau
            // en multijoueur si un conteneur accepte de nombreux petits objets empilables.
            for (int pass = 0; pass < 16; pass++)
            {
                if (!TryReloadOnePass(character, targetHeldItem, targetInventory)) { break; }
            }

            // Objet a emplacement UNIQUE avec durabilite (bonbonne de
            // chalumeau, chargeur de mitraillette...), par opposition aux
            // munitions qui s'empilent (revolver) : la boucle ci-dessus ne
            // peut rien inserer si l'emplacement est deja occupe, meme si
            // l'objet en place n'est qu'a moitie plein. On cherche alors un
            // remplacant de MEILLEURE condition parmi les memes candidats,
            // et on echange -- l'ancien retourne dans l'inventaire du
            // personnage (ou tombe au sol si aucune place), le nouveau
            // prend sa place.
            TryReloadSwapForBetterCondition(character, targetHeldItem, targetInventory);
        }

        private static void TryReloadSwapForBetterCondition(Character character, Item targetHeldItem, ItemInventory targetInventory)
        {
            // Rapport de bug joueur : sur le fusil d'assaut, targetInventory
            // (l'inventaire propre de l'arme) contient A LA FOIS le
            // chargeur ET un accessoire (lunette/lampe torche -- meme
            // <ItemContainer>, capacite totale etendue par <SubContainer>,
            // confirme dans assaultrifle.xml par ses DEUX <SlotIcon>
            // distincts). Comparer les Condition de TOUT le contenu sans
            // distinction pouvait selectionner la lunette comme "worst" (sa
            // Condition peut etre plus basse que celle d'un chargeur a
            // moitie plein) -- elle se faisait alors ejecter de l'arme sans
            // jamais pouvoir etre remplacee par une munition (type
            // incompatible), cassant le rechargement et faisant
            // "disparaitre" la lunette quelque part dans l'inventaire du
            // personnage. Fix : ne comparer que des objets du MEME PREFAB
            // qu'un candidat de rechargement disponible -- exclut
            // naturellement tout accessoire, aucune munition ne partageant
            // jamais son identifiant avec une lunette/lampe torche.
            var candidates = GatherReloadCandidates(character, targetHeldItem)
                .Where(c => c != null && c != targetHeldItem)
                .ToList();
            if (candidates.Count == 0) { return; }

            Item worst = null;
            foreach (Item contained in targetInventory.AllItems)
            {
                if (contained == null || contained.NonInteractable || contained.IsFullCondition) { continue; }
                if (!candidates.Any(c => c.Prefab == contained.Prefab)) { continue; }
                if (worst == null || contained.Condition < worst.Condition) { worst = contained; }
            }
            if (worst == null) { return; } // vide, ou deja au maximum -- rien a ameliorer

            Item best = null;
            foreach (Item candidate in candidates)
            {
                if (candidate.Prefab != worst.Prefab) { continue; }
                if (candidate.Condition <= worst.Condition) { continue; }
                if (best == null || candidate.Condition > best.Condition) { best = candidate; }
            }
            if (best == null) { return; }

            // Echange veritable plutot qu'un simple "retire puis replace" :
            // on retire d'abord "best" de SA position actuelle -- ca libere
            // exactement l'emplacement qu'il faut pour y remettre "worst".
            // L'ordre precedent (retirer worst, puis chercher n'importe
            // quelle place libre) echouait des que l'inventaire etait
            // plein PAR AILLEURS (le seul emplacement encore "libre" etant
            // justement celui que best occupait, pas encore vacant a ce
            // moment-la) -- worst tombait alors systematiquement au sol.
            Inventory bestParentInventory = best.ParentInventory;
            int bestSlotIndex = bestParentInventory?.FindIndex(best) ?? -1;

            bestParentInventory?.RemoveItem(best);
            targetInventory.RemoveItem(worst);

            bool placed = bestParentInventory != null && bestSlotIndex >= 0
                && bestParentInventory.TryPutItem(worst, bestSlotIndex, true, false, character);
            if (!placed)
            {
                // Demande utilisateur : un chargeur ejecte encore utile
                // (pas a 0% -- sinon il n'aurait meme pas ete choisi comme
                // "worst" plus haut, un objet a IsFullCondition==true etant
                // exclu, mais le meme principe vaut pour tout etat
                // intermediaire) ne doit jamais tomber directement au sol
                // s'il existe une place ailleurs. Reutilise
                // RelocateItemSafely -- meme ordre de priorite deja utilise
                // et valide ailleurs dans ce mod : inventaire personnel
                // d'abord, puis un conteneur tenu en main, puis la barre de
                // raccourcis, et seulement en tout dernier recours le sol.
                RelocateItemSafely(character, worst);
            }

            targetInventory.TryPutItem(best, character);
        }

        private static bool TryReloadOnePass(Character character, Item targetHeldItem, ItemInventory targetInventory)
        {
            foreach (Item candidate in GatherReloadCandidates(character, targetHeldItem))
            {
                if (candidate == null || candidate == targetHeldItem) { continue; }
                if (targetInventory.TryPutItem(candidate, character)) { return true; }
            }
            return false;
        }

        private static readonly Identifier[] AttachmentReloadBlacklistTags =
        {
            "attachment_optic".ToIdentifier(),
            "attachment_barrel".ToIdentifier(),
            "attachment_underbarrel".ToIdentifier(),
            "flashlight_t".ToIdentifier(),
            "laser_t".ToIdentifier(),
            "co_riflecoil".ToIdentifier()
        };

        private static bool IsValidReloadCandidate(Item candidate, Item targetHeldItem)
        {
            if (candidate == null || candidate == targetHeldItem || candidate.NonInteractable) { return false; }
            string subcategory = candidate.Prefab?.Subcategory;
            if (!string.IsNullOrEmpty(subcategory) && string.Equals(subcategory, "Attachments", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            if (candidate.HasTag(AttachmentReloadBlacklistTags))
            {
                return false;
            }
            return true;
        }

        private static IEnumerable<Item> GatherReloadCandidates(Character character, Item targetHeldItem)
        {
            foreach (Item held in character.HeldItems)
            {
                if (held == targetHeldItem) { continue; }
                if (IsValidReloadCandidate(held, targetHeldItem)) { yield return held; }
                if (held.OwnInventory != null)
                {
                    foreach (Item nested in held.OwnInventory.AllItems)
                    {
                        if (IsValidReloadCandidate(nested, targetHeldItem)) { yield return nested; }
                    }
                }
            }

            CharacterInventory inventory = character?.Inventory;
            InvSlotType[] slotTypes = inventory?.SlotTypes;
            if (inventory == null || slotTypes == null) { yield break; }
            int count = Math.Min(inventory.Capacity, slotTypes.Length);
            for (int i = 0; i < count; i++)
            {
                if (slotTypes[i] != InvSlotType.Any) { continue; }
                Item item = SafeGetItemAt(inventory, i);
                if (IsValidReloadCandidate(item, targetHeldItem)) { yield return item; }
            }
            foreach (InvSlotType targetType in WornContainerSlotTypes)
            {
                for (int slotIndex = 0; slotIndex < count; slotIndex++)
                {
                    if (slotTypes[slotIndex] != targetType) { continue; }
                    Item worn = SafeGetItemAt(inventory, slotIndex);
                    if (worn?.OwnInventory == null) { continue; }
                    foreach (Item contained in worn.OwnInventory.AllItems)
                    {
                        if (IsValidReloadCandidate(contained, targetHeldItem)) { yield return contained; }
                    }
                }
            }
        }

        // item.ParentInventory EST l'inventaire qui compte -- jamais
        // Character.Controlled.Inventory. Cette fonction est consultee pour
        // n'importe quel personnage (via IsInLimbSlot/HasEquippedItem, eux-
        // memes appeles par le jeu pour N'IMPORTE QUEL personnage affiche a
        // l'ecran, pas seulement le joueur local) -- la figer sur
        // Character.Controlled la rendait tourjours fausse des qu'on
        // regardait un allie (saisi ou soigne), empechant tout le rendu
        // visuel Ceinture/Armes dans le dos/Gilet/Dispositif lumineux de se
        // synchroniser pour lui.
        public static bool IsInManagedSlot(Item item, ManagedItemDef def)
        {
            if (def == null || !(item?.ParentInventory is CharacterInventory inventory)) { return false; }
            if (!TryFindSlotIndex(inventory, def.SlotType, out int slotIndex)) { return false; }
            return SafeGetItemsAt(inventory, slotIndex).Contains(item);
        }

        public const int SlotSpacing = 4;
        // Toute la rangee d'equipement (les 6 types vanilla habituels +
        // nos 5 emplacements dedies), dans l'ordre d'affichage voulu.
        private static readonly InvSlotType[] EquipmentRowTypes =
        {
            InvSlotType.Card, InvSlotType.Head, InvSlotType.InnerClothes, InvSlotType.OuterClothes,
            InvSlotType.Headset, InvSlotType.Bag,
            GlassesSlotType, BeltSlotType, BackWeaponSlotType, VestSlotType, FlashlightSlotType
        };

        // Confirme en jeu (capture d'ecran + description precise de
        // l'utilisateur : deux icones DIFFERENTES clignotant au MEME
        // endroit) : le systeme natif Gauche/Droite de
        // CharacterInventory.SetSlotPositions (utilise des que deux
        // personnages sont affiches en meme temps -- soigne ou saisi) fait
        // se chevaucher plusieurs emplacements de la rangee d'equipement,
        // vanilla ET les notres, une fois la capacite totale portee a 48
        // (bien au-dela de ce pour quoi ce calcul a ete concu). Patcher
        // directement SetSlotPositions a ete ecarte : plus de 900
        // instructions IL, bien trop dense et risque a modifier a l'aveugle
        // sans pouvoir tester en jeu soi-meme.
        // A la place, des qu'un DEUXIEME personnage est affiche
        // (CurrentLayout != Default), on calcule nous-memes la position de
        // TOUTE la rangee d'equipement -- y compris les 6 types vanilla,
        // pas seulement les notres -- ce qui contourne entierement le
        // calcul natif pour cet ensemble precis dans ce mode. Le cas a un
        // seul personnage (Default) n'est pas touche, deja confirme
        // parfait.
        internal const int DualLayoutRowMargin = 20;

        // Cote gauche : ne jamais partir du bord de l'ecran (20px fixes) --
        // c'est la zone reservee aux icones de signalement rapide (breche,
        // incendie, panne...) et a la fenetre de chat, qui peut s'ouvrir
        // par la gauche. On repart plutot juste apres HUDLayoutSettings.
        // ChatBoxArea.Right, une zone deja calculee par le jeu lui-meme et
        // qui s'adapte automatiquement (chat ouvert/ferme, resolution...)
        // au lieu d'un pixel fixe devine a l'aveugle.
        private static int GetDualLayoutLeftStartX()
        {
            return Math.Max(DualLayoutRowMargin, HUDLayoutSettings.ChatBoxArea.Right + DualLayoutRowMargin);
        }

        // CurrentLayout passe a Right des qu'une fenetre de sante est
        // ouverte -- meme la MIENNE, meme SEUL, sans personne d'autre
        // affiche a l'ecran (confirme en jeu : ouvrir son propre
        // inventaire/interface medicale suffisait a declencher notre
        // recalcul, provoquant un effet miroir sur la barre de raccourcis
        // la ou le rendu natif (Default) etait deja correct). Nos
        // fonctions de repositionnement ne doivent donc s'activer QUE
        // quand un DEUXIEME personnage est reellement affiche en meme
        // temps -- jamais sur la seule base de CurrentLayout.
        public static bool IsDualCharacterDisplayActive()
        {
            Character controlled = Character.Controlled;
            if (controlled == null) { return false; }
            Character other = CharacterHealth.OpenHealthWindow?.Character ?? controlled.SelectedCharacter;
            return other != null && other != controlled;
        }

        public static bool TryGetDualLayoutEquipmentPosition(CharacterInventory inventory, VisualSlot slot, InvSlotType slotType, out Point targetLocation)
        {
            targetLocation = default;
            if (inventory.CurrentLayout == CharacterInventory.Layout.Default) { return false; }
            if (!IsDualCharacterDisplayActive()) { return false; }

            int order = Array.IndexOf(EquipmentRowTypes, slotType);
            if (order < 0) { return false; }

            bool isLeft = inventory.CurrentLayout == CharacterInventory.Layout.Left;
            int stepX = slot.Rect.Width + SlotSpacing;
            int baseY = GameMain.GraphicsHeight - slot.Rect.Height - 110;

            // Ordre de lecture naturel (1, 2, 3...) des DEUX cotes : seul
            // le point de depart du bloc entier differe (pres du chat a
            // gauche, cale contre le bord droit a droite) -- "order"
            // avance toujours vers la DROITE, jamais en miroir.
            int x;
            if (isLeft)
            {
                x = GetDualLayoutLeftStartX() + order * stepX;
            }
            else
            {
                int rightStartX = GameMain.GraphicsWidth - DualLayoutRowMargin - EquipmentRowTypes.Length * stepX;
                x = rightStartX + order * stepX;
            }

            targetLocation = new Point(x, baseY);
            return true;
        }

        // Meme principe pour la barre de raccourcis vanilla (emplacements
        // "Any") : elle non plus n'est pas epargnee par le bug de
        // chevauchement du calcul natif Gauche/Droite une fois la capacite
        // portee a 48 -- confirme en jeu par l'utilisateur ("les barres de
        // raccourcis sont toujours en train de se chevaucher"). Meme
        // traitement que la rangee d'equipement : une deuxieme rangee,
        // sous la premiere, positionnee entierement par nous des qu'un
        // deuxieme personnage est affiche.
        public static bool TryGetDualLayoutHotbarPosition(CharacterInventory inventory, VisualSlot slot, int slotIndex, out Point targetLocation)
        {
            targetLocation = default;
            if (inventory == null || slot == null || inventory.CurrentLayout == CharacterInventory.Layout.Default) { return false; }
            if (!SafeGetSlotType(inventory, slotIndex, out InvSlotType hotbarSlotType) || hotbarSlotType != InvSlotType.Any) { return false; }
            if (!IsDualCharacterDisplayActive()) { return false; }

            InvSlotType[] slotTypes = inventory.SlotTypes;
            if (slotTypes == null) { return false; }
            int limit = Math.Min(inventory.Capacity, slotTypes.Length);
            int order = 0;
            int totalCount = 0;
            for (int i = 0; i < limit; i++)
            {
                if (slotTypes[i] != InvSlotType.Any) { continue; }
                if (i < slotIndex) { order++; }
                totalCount++;
            }

            bool isLeft = inventory.CurrentLayout == CharacterInventory.Layout.Left;
            int stepX = slot.Rect.Width + SlotSpacing;
            int baseY = GameMain.GraphicsHeight - slot.Rect.Height - 40;

            // Meme logique que TryGetDualLayoutEquipmentPosition : ordre
            // naturel des deux cotes, jamais en miroir.
            int x;
            if (isLeft)
            {
                x = GetDualLayoutLeftStartX() + order * stepX;
            }
            else
            {
                int rightStartX = GameMain.GraphicsWidth - DualLayoutRowMargin - totalCount * stepX;
                x = rightStartX + order * stepX;
            }

            targetLocation = new Point(x, baseY);
            return true;
        }

        // Barre de raccourcis en mode NORMAL (mono-personnage, Default) :
        // decalee vers la droite pour degager la zone de chat (voir
        // GetDualLayoutLeftStartX, deja calculee dynamiquement par le jeu
        // -- resolution, chat ouvert/ferme...), en conservant l'espacement
        // natif (stepX) entre emplacements. Meme mecanisme que
        // TryGetDualLayoutHotbarPosition, jamais essaye pour ce cas avant :
        // trois tentatives precedentes modifiaient InteractRect/DrawOffset
        // directement depuis un Prefix de UpdateSlot seul, ce qui deplace
        // la zone cliquable SANS deplacer l'icone affichee (Rect+DrawOffset
        // gouverne le dessin -- confirme par l'IL de DrawSlot -- alors que
        // InteractRect+DrawOffset gouverne le clic -- confirme par l'IL de
        // UpdateSlot -- deux formules distinctes). Cette fonction, elle,
        // s'integre au pipeline ApplyTargetPosition/RequiresCustomPositioning
        // deja utilise et fiable pour nos propres emplacements geres :
        // le MEME Rectangle cible est ecrit directement dans Rect ET
        // InteractRect (DrawOffset remis a zero), a la fois pendant
        // UpdateSlot (clic, meme frame) et DrawSlot (affichage).
        public static bool TryGetSingleCharacterHotbarPosition(CharacterInventory inventory, VisualSlot slot, int slotIndex, out Point targetLocation)
        {
            targetLocation = default;

            // Rapport de bug joueur : la barre de raccourcis se retrouvait
            // "tres a gauche" (retour a la position vanilla non corrigee)
            // des l'ouverture de sa PROPRE interface medicale avec la
            // touche H, sans aucun allie affiche. Cause : comme documente
            // sur IsDualCharacterDisplayActive ci-dessus (CurrentLayout
            // passe a Right meme seul, meme sans personne d'autre affiche),
            // ce garde-fou se basait encore sur CurrentLayout==Default
            // plutot que sur IsDualCharacterDisplayActive() -- il bloquait
            // donc notre repositionnement des que CurrentLayout changeait,
            // meme hors affichage a deux personnages, ce qui ramenait le
            // calcul natif d'origine (celui-la meme que cette fonction
            // corrige habituellement). TryGetDualLayoutHotbarPosition,
            // essaye juste avant dans TryGetTargetRect, prend deja en
            // charge le vrai cas a deux personnages -- celle-ci doit donc
            // s'activer des que ce n'est PAS le cas, quel que soit
            // CurrentLayout.
            if (inventory == null || slot == null || IsDualCharacterDisplayActive()) { return false; }
            if (!SafeGetSlotType(inventory, slotIndex, out InvSlotType singleSlotType) || singleSlotType != InvSlotType.Any) { return false; }

            InvSlotType[] slotTypes = inventory.SlotTypes;
            if (slotTypes == null) { return false; }
            int limit = Math.Min(inventory.Capacity, slotTypes.Length);
            int order = 0;
            int totalCount = 0;
            for (int i = 0; i < limit; i++)
            {
                if (slotTypes[i] != InvSlotType.Any) { continue; }
                if (i < slotIndex) { order++; }
                totalCount++;
            }

            // Marge supplementaire au-dela de GetDualLayoutLeftStartX() --
            // un chevauchement leger persistait avec seulement la marge de
            // base (DualLayoutRowMargin), pensee pour le cas a deux
            // personnages.
            const int ExtraChatMargin = 24;

            int baseWidth = CharacterInventory.SlotSize.X > 0 ? CharacterInventory.SlotSize.X : slot.Rect.Width;
            int stepX = baseWidth + SlotSpacing;
            int startX = GetDualLayoutLeftStartX() + ExtraChatMargin;

            // 2026-09-13 -- degager le chat ne doit jamais pousser la barre
            // SOUS les emplacements personnels vanilla de la meme ligne (meme
            // garde-fou que SetSlotPositions vanilla). Sans effet en
            // Layout.Right. Voir TryGetEquipmentExtensionSlotTargetLocation.
            if (TryGetVanillaPersonalRowBounds(inventory, out Rectangle personalRow)
                && personalRow.Top < slot.Rect.Bottom && personalRow.Bottom > slot.Rect.Top)
            {
                int hotbarWidth = totalCount * stepX - SlotSpacing;
                int maxStartX = personalRow.Left - EquipmentRowGap - hotbarWidth;
                startX = Math.Max(HUDLayoutSettings.Padding, Math.Min(startX, maxStartX));
            }

            int x = startX + order * stepX;

            targetLocation = new Point(x, slot.Rect.Y);
            return true;
        }

        // 2026-09-13 -- rangee d'equipement etendue (Lunettes/Ceinture/Armes
        // dans le dos/Gilet/Dispositif lumineux), hors affichage double.
        // Rapports okto_pie (2026-08-25), ChrisCross (2026-08-28), George9890
        // (2026-09-04) : nos emplacements recouvraient les touches 9 et 0.
        // Confirme par lecture du code : la barre de raccourcis est ancree a
        // GAUCHE (bord du chat) et grandit vers la droite, la rangee
        // d'equipement est ancree a DROITE (BottomRightInfoArea) et grandit
        // vers la gauche ; les deux grandissent avec GUI.Scale et
        // Inventory.UIScale et rien ne verifiait l'ecart. Position calculee a
        // chaque appel depuis les rectangles reels : rangee unique si elle ne
        // touche pas la barre, sinon deuxieme rangee au-dessus des
        // emplacements personnels (repond aussi a la demande de seconde
        // rangee de George9890).
        private static readonly InvSlotType[] EquipmentExtensionTypes =
        {
            GlassesSlotType, BeltSlotType, BackWeaponSlotType, VestSlotType, FlashlightSlotType
        };

        private static int EquipmentRowGap => GUI.IntScale(10);

        public static bool TryGetVanillaPersonalRowBounds(CharacterInventory inventory, out Rectangle bounds)
        {
            bounds = Rectangle.Empty;
            VisualSlot[] visualSlots = inventory?.visualSlots;
            InvSlotType[] slotTypes = inventory?.SlotTypes;
            if (visualSlots == null || slotTypes == null) { return false; }

            int limit = Math.Min(inventory.Capacity, Math.Min(slotTypes.Length, visualSlots.Length));
            for (int i = 0; i < limit; i++)
            {
                if (slotTypes[i] == InvSlotType.None || !CharacterInventory.PersonalSlots.HasFlag(slotTypes[i])) { continue; }
                VisualSlot personalSlot = visualSlots[i];
                if (personalSlot == null) { continue; }

                Rectangle r = personalSlot.Rect;
                r.Location += personalSlot.DrawOffset.ToPoint();
                bounds = bounds == Rectangle.Empty ? r : Rectangle.Union(bounds, r);
            }
            return bounds != Rectangle.Empty;
        }

        // Barre de raccourcis TELLE QUE TryGetSingleCharacterHotbarPosition
        // la place (calcul direct, jamais lu depuis Rect). Faux en vue double.
        public static bool TryGetSingleCharacterHotbarBounds(CharacterInventory inventory, out Rectangle bounds)
        {
            bounds = Rectangle.Empty;
            VisualSlot[] visualSlots = inventory?.visualSlots;
            InvSlotType[] slotTypes = inventory?.SlotTypes;
            if (visualSlots == null || slotTypes == null) { return false; }

            int first = Array.IndexOf(slotTypes, InvSlotType.Any);
            int last = Array.LastIndexOf(slotTypes, InvSlotType.Any);
            if (first < 0 || last < 0 || last >= visualSlots.Length || last >= inventory.Capacity) { return false; }
            VisualSlot firstSlot = visualSlots[first];
            VisualSlot lastSlot = visualSlots[last];
            if (firstSlot == null || lastSlot == null) { return false; }

            if (!TryGetSingleCharacterHotbarPosition(inventory, firstSlot, first, out Point firstPos)) { return false; }
            if (!TryGetSingleCharacterHotbarPosition(inventory, lastSlot, last, out Point lastPos)) { return false; }

            bounds = Rectangle.Union(new Rectangle(firstPos, firstSlot.Rect.Size), new Rectangle(lastPos, lastSlot.Rect.Size));
            return true;
        }

        public static bool TryGetEquipmentExtensionSlotTargetLocation(CharacterInventory inventory, VisualSlot slot, InvSlotType slotType, out Point targetLocation)
        {
            targetLocation = default;
            int order = Array.IndexOf(EquipmentExtensionTypes, slotType);
            if (order < 0 || slot == null || inventory?.visualSlots == null || inventory.SlotTypes == null) { return false; }

            if (!TryFindSlotIndex(inventory, InvSlotType.Bag, out int bagIndex))
            {
                bagIndex = BagSlotIndex;
            }
            if (bagIndex < 0 || bagIndex >= inventory.visualSlots.Length || bagIndex >= inventory.Capacity) { return false; }
            VisualSlot bagSlot = inventory.visualSlots[bagIndex];
            if (bagSlot == null) { return false; }

            Rectangle bagRect = bagSlot.Rect;
            bagRect.Location += bagSlot.DrawOffset.ToPoint();

            // Pas uniforme (taille de base) : CreateSlots elargit un slot qui
            // contient un conteneur a InventoryTopSprite.
            int count = EquipmentExtensionTypes.Length;
            int slotWidth = CharacterInventory.SlotSize.X > 0 ? CharacterInventory.SlotSize.X : slot.Rect.Width;
            int slotHeight = CharacterInventory.SlotSize.Y > 0 ? CharacterInventory.SlotSize.Y : slot.Rect.Height;
            int stepX = slotWidth + SlotSpacing;
            int rowWidth = count * stepX - SlotSpacing;

            // 1) Rangee unique a gauche du Sac (disposition historique).
            Rectangle singleRow = new Rectangle(bagRect.Left - count * stepX, bagRect.Top, rowWidth, slotHeight);
            bool wrap = singleRow.Left < HUDLayoutSettings.Padding;
            if (!wrap && TryGetSingleCharacterHotbarBounds(inventory, out Rectangle hotbar))
            {
                hotbar.Inflate(EquipmentRowGap, 0);
                wrap = hotbar.Intersects(singleRow);
            }
            if (!wrap)
            {
                targetLocation = new Point(bagRect.Left - (order + 1) * stepX, bagRect.Top);
                return true;
            }

            // 2) Deuxieme rangee : meme ecart vertical que personalSlotY du
            // jeu (SetSlotPositions, Layout.Right/Left).
            int spacing = GUI.IntScale(5);
            int indicatorHeight = (int)((Inventory.UnequippedIndicator?.size.Y ?? 16f) * Inventory.UIScale);
            int upperY = bagRect.Top - (slotHeight + spacing * 4 + Inventory.ContainedIndicatorHeight + indicatorHeight);

            // Alignee a droite sur les personnels, jamais sur la barre de
            // sante ni les icones d'afflictions.
            int rightEdge = TryGetVanillaPersonalRowBounds(inventory, out Rectangle personalRow) ? personalRow.Right : bagRect.Right;
            int healthLeft = Math.Min(HUDLayoutSettings.HealthBarArea.Left, HUDLayoutSettings.HealthBarAfflictionArea.Left);
            if (healthLeft > 0) { rightEdge = Math.Min(rightEdge, healthLeft - EquipmentRowGap); }
            int rowLeft = Math.Max(HUDLayoutSettings.Padding, rightEdge - rowWidth);

            targetLocation = new Point(rowLeft + (count - 1 - order) * stepX, upperY);
            return true;
        }

        // Point d'entree unique : calcule le rectangle CIBLE pour n'importe
        // lequel de nos emplacements, a la taille reelle du slot. Utilise
        // directement pour les tests "la souris est-elle dessus" -- JAMAIS
        // via slot.InteractRect + DrawOffset, car ces deux champs se sont
        // reveles totalement decouples l'un de l'autre pour nos
        // emplacements (confirme par le diagnostic : InteractRect restait
        // bloque a une position sans aucun rapport avec Rect).
        public static bool TryGetTargetRect(CharacterInventory inventory, VisualSlot slot, int slotIndex, InvSlotType slotType, out Rectangle rect)
        {
            rect = default;
            bool found;
            Point targetLocation;

            if (TryGetDualLayoutEquipmentPosition(inventory, slot, slotType, out targetLocation))
            {
                found = true;
            }
            else if (TryGetDualLayoutHotbarPosition(inventory, slot, slotIndex, out targetLocation))
            {
                found = true;
            }
            else if (TryGetSingleCharacterHotbarPosition(inventory, slot, slotIndex, out targetLocation))
            {
                found = true;
            }
            else if (Array.IndexOf(EquipmentExtensionTypes, slotType) >= 0)
            {
                // 2026-09-13 -- voir TryGetEquipmentExtensionSlotTargetLocation
                // (chevauchement des touches 9 et 0). Remplace l'ancien
                // chainage TryGetGlassesSlotTargetLocation /
                // TryGetChainedSlotTargetLocation, desormais inutilise.
                found = TryGetEquipmentExtensionSlotTargetLocation(inventory, slot, slotType, out targetLocation);
            }
            else if (slotType == InvSlotType.LeftHand)
            {
                found = TryGetHandSlotTargetLocation(inventory, slot, true, out targetLocation);
            }
            else if (slotType == InvSlotType.RightHand)
            {
                found = TryGetHandSlotTargetLocation(inventory, slot, false, out targetLocation);
            }
            else
            {
                return false;
            }

            if (!found) { return false; }
            rect = new Rectangle(targetLocation.X, targetLocation.Y, slot.Rect.Width, slot.Rect.Height);
            return true;
        }

        // Ecrit directement Rect et InteractRect a la position cible (au
        // lieu de passer par DrawOffset, dont on ne peut plus se fier a ce
        // qu'il applique de la meme facon aux deux champs). DrawOffset
        // remis a zero -- inutile puisque Rect EST deja la position finale.
        public static void ApplyTargetPosition(CharacterInventory inventory, VisualSlot slot, int slotIndex, InvSlotType slotType)
        {
            if (!TryGetTargetRect(inventory, slot, slotIndex, slotType, out Rectangle target)) { return; }

            slot.Rect = target;
            Rectangle interact = target;
            interact.Inflate(5, 5);
            slot.InteractRect = interact;
            slot.DrawOffset = Vector2.Zero;
        }

        // Regle EXACTE d'un emplacement Any vanilla (CharacterInventory,
        // placement par index) : au moins un composant Pickable declare
        // "Any". Lu sur les composants, jamais sur Item.AllowedSlots (modifie
        // par Patch_Item_AllowedSlots). Le Wearable synthetique (slots="Bag")
        // n'ajoute jamais Any.
        public static bool IsAcceptedInVanillaAnySlot(Item item)
        {
            if (item == null) { return false; }
            foreach (Pickable pickable in item.GetComponents<Pickable>())
            {
                if (pickable.AllowedSlots != null && pickable.AllowedSlots.Contains(InvSlotType.Any)) { return true; }
            }
            return false;
        }

        // Chalumeau, cutter a plasma ET lance-flammes (chacun de ses deux
        // variantes) acceptent tous, en vanilla, N'IMPORTE QUELLE bonbonne
        // dans leur unique emplacement de carburant (Containable items=
        // "weldingtoolfuel,oxygensource" identique sur les quatre outils
        // dans tools.xml -- verifie sur l'ensemble de Content/Items, aucun
        // autre objet ne partage ce motif). Se tromper (bonbonne d'oxygene
        // dans un outil "gaz", ou bonbonne de gaz dans le cutter a plasma
        // "oxygene") est TOLERE a l'insertion mais declenche une explosion
        // des que la bonbonne se vide (StatusEffect dedie sur chaque
        // outil) -- un piege facile a declencher par erreur, d'autant plus
        // avec le rechargement automatique (ApiHelpers.TryAutoReload)
        // qui pourrait choisir la mauvaise bonbonne sans distinction. On
        // interdit donc l'insertion elle-meme.
        private static readonly HashSet<string> WeldingFuelIdentifiers = new HashSet<string>
        {
            "weldingfueltank", "incendiumfueltank",
        };
        private static readonly HashSet<string> OxygenSourceIdentifiers = new HashSet<string>
        {
            "oxygentank", "oxygenitetank",
        };
        // Chalumeau ET lance-flammes (deux variantes) veulent du gaz de
        // soudure -- seul le cutter a plasma veut de l'oxygene (polarite
        // inversee).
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

    // Empeche d'inserer la mauvaise bonbonne dans le chalumeau ou le
    // cutter a plasma (voir ApiHelpers.VetoFuelTankMismatch). Les deux
    // surcharges de CanBeContained sont patchees car les differents
    // chemins d'insertion (glisser-depose, TryPutItem, rechargement
    // automatique...) ne passent pas tous forcement par la meme.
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
                    else if (createNetworkEvent || !(GameMain.NetworkMember?.IsClient == true)) { existing.Drop(user); }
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
            if (targetHandIndex >= 0 && targetHandIndex < inventory.Capacity && !requiredIndices.Contains(targetHandIndex))
            {
                requiredIndices.Add(targetHandIndex);
            }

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

                // Si l'objet deplace retourne dans BackWeaponSlotType sur le meme inventaire,
                // on n'emet qu'un seul evenement reseau final une fois les deux slots mis a jour.
                bool placed = inventory.TryPutItem(item, targetHandIndex, false, false, user, swapDisplacedToBack ? false : createNetworkEvent, false, true);
                if (!placed)
                {
                    if (PutItemMethod != null && hasBackSlot)
                    {
                        PutItemMethod.Invoke(inventory, new object[] { item, backSlotIndex, user, false, false, false });
                    }
                    else if (createNetworkEvent || !(GameMain.NetworkMember?.IsClient == true))
                    {
                        item.Drop(user);
                    }
                    foreach (Item d in displaced)
                    {
                        if (!inventory.TryPutItem(d, targetHandIndex, false, false, user, false, false, false)
                            && !inventory.TryPutItem(d, user))
                        {
                            if (owner != null) { ApiHelpers.RelocateItemSafely(owner, d, false); }
                            else if (!(GameMain.NetworkMember?.IsClient == true)) { d.Drop(user); }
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
                        else if (createNetworkEvent || !(GameMain.NetworkMember?.IsClient == true)) { d.Drop(user); }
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
                if (ApiHelpers.IsRestoringInventory && !(GameMain.NetworkMember?.IsClient == true))
                {
                    // 2026-12-07 -- le Drop() inconditionnel envoyait l'objet au
                    // sol meme quand un emplacement libre existait ailleurs (le
                    // Postfix ci-dessous tentait ensuite RelocateItemSafely, mais
                    // l'objet avait deja touche le sol : Pickable cree puis
                    // resynchronise, d'ou les objets qui "reviennent au sol" une
                    // seconde apres le chargement d'une carte). On tente d'abord
                    // le relogement (contenu tenu -> contenu porte -> emplacement
                    // Any vide) ; Drop ne reste que le dernier recours de
                    // RelocateItemSafely quand il n'y a vraiment aucune place.
                    // Meme ordre que le Postfix (ici createNetworkEvent=false,
                    // comme lui), donc meme resultat final, mais sans l'etape
                    // intermediaire "au sol".
                    Character owner = user ?? (inventory.Owner as Character);
                    if (owner != null)
                    {
                        ApiHelpers.RelocateItemSafely(owner, item, false);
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
            if (GameMain.NetworkMember != null && GameMain.NetworkMember.IsClient) { return; }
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

            ApiHelpers.RelocateItemSafely(owner, item, false);
            __result = true;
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
                    if (GameMain.NetworkMember != null && GameMain.NetworkMember.IsClient && (!createNetworkEvent || ApiHelpers.IsRestoringInventory))
                    {
                        return false;
                    }
                    Character owner = user ?? (__instance.Owner as Character);
                    if (owner != null) { ApiHelpers.RelocateItemSafely(owner, item, createNetworkEvent); }
                    else if (createNetworkEvent || !(GameMain.NetworkMember?.IsClient == true)) { item.Drop(user); }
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
                LuaCsLogger.LogError("[API C#] Exception dans Patch_PutItem_RedirectManagedFromBag (objet '" + item?.Prefab?.Identifier.Value + "', inventaire de '" + __instance?.Owner?.ToString() + "') -- capturee, repli sur le comportement natif : " + ex);
                return true;
            }
        }
    }

    [HarmonyPatch(typeof(CharacterInventory), nameof(CharacterInventory.HideSlot))]
    static class Patch_HideSlot_HandSlotsDuringDrag
    {
        static void Postfix(CharacterInventory __instance, int i, ref bool __result)
        {
            if (!__result) { return; }
            if (__instance.Owner != Character.Controlled) { return; }
            if (!ApiHelpers.SafeGetSlotType(__instance, i, out InvSlotType slotType)) { return; }
            if (slotType != InvSlotType.LeftHand && slotType != InvSlotType.RightHand) { return; }
            if (Inventory.DraggingItems == null || Inventory.DraggingItems.Count == 0) { return; }
            foreach (Item dragged in Inventory.DraggingItems)
            {
                if (dragged == null) { continue; }
                Holdable holdable = dragged.GetComponent<Holdable>();
                if (holdable?.AllowedSlots != null && holdable.AllowedSlots.Any(s => s.HasFlag(slotType)))
                {
                    __result = false;
                    return;
                }
            }
        }
    }

    [HarmonyPatch(typeof(CharacterInventory), "GetQuickUseAction")]
    static class Patch_GetQuickUseAction_BackWeapon
    {
        static void Postfix(CharacterInventory __instance, Item item, ref CharacterInventory.QuickUseAction __result)
        {
            if (__instance == null || item == null) { return; }
            if (!ApiHelpers.TryGetManagedItem(item, out var def) || def.SlotType != ApiHelpers.BackWeaponSlotType) { return; }

            if (ApiHelpers.IsInManagedSlot(item, def))
            {
                __result = CharacterInventory.QuickUseAction.Equip;
                return;
            }

            if (__result == CharacterInventory.QuickUseAction.None
                && !ApiHelpers.IsAcceptedInVanillaAnySlot(item)
                && ApiHelpers.TryFindSlotIndex(__instance, ApiHelpers.BackWeaponSlotType, out int backSlotIndex)
                && ApiHelpers.SafeGetItemAt(__instance, backSlotIndex) == null
                && __instance.FindIndices(item).Any(idx =>
                    ApiHelpers.SafeGetSlotType(__instance, idx, out InvSlotType heldSlotType)
                    && (heldSlotType == InvSlotType.LeftHand || heldSlotType == InvSlotType.RightHand)))
            {
                __result = CharacterInventory.QuickUseAction.Equip;
            }
        }
    }

    [HarmonyPatch(typeof(CharacterInventory), nameof(CharacterInventory.QuickUseItem))]
    static class Patch_QuickUseItem_BackWeapon
    {
        static bool Prefix(CharacterInventory __instance, Item item)
        {
            if (__instance == null || item == null) { return true; }
            if (!ApiHelpers.TryGetManagedItem(item, out var def) || def.SlotType != ApiHelpers.BackWeaponSlotType) { return true; }

            Character owner = __instance.Owner as Character;

            if (ApiHelpers.IsInManagedSlot(item, def))
            {
                Holdable holdable = item.GetComponent<Holdable>();
                if (holdable?.AllowedSlots == null || __instance.SlotTypes == null) { return true; }

                bool hasRight = ApiHelpers.TryFindSlotIndex(__instance, InvSlotType.RightHand, out int rightIdx);
                bool hasLeft = ApiHelpers.TryFindSlotIndex(__instance, InvSlotType.LeftHand, out int leftIdx);

                bool allowsRight = holdable.AllowedSlots.Any(s => s.HasFlag(InvSlotType.RightHand));
                bool allowsLeft = holdable.AllowedSlots.Any(s => s.HasFlag(InvSlotType.LeftHand));
                bool twoHanded = holdable.AllowedSlots.Any(s => s.HasFlag(InvSlotType.RightHand) && s.HasFlag(InvSlotType.LeftHand));

                int targetHandIndex = -1;
                if (!twoHanded)
                {
                    if (allowsRight && hasRight && ApiHelpers.SafeGetItemAt(__instance, rightIdx) == null)
                    {
                        targetHandIndex = rightIdx;
                    }
                    else if (allowsLeft && hasLeft && ApiHelpers.SafeGetItemAt(__instance, leftIdx) == null)
                    {
                        targetHandIndex = leftIdx;
                    }
                }
                if (targetHandIndex < 0 && allowsRight && hasRight)
                {
                    targetHandIndex = rightIdx;
                }
                if (targetHandIndex < 0 && allowsLeft && hasLeft)
                {
                    targetHandIndex = leftIdx;
                }
                if (targetHandIndex < 0) { return true; }

                __instance.TryPutItem(item, targetHandIndex, true, false, owner, true, false, true);
                return false;
            }

            if (!ApiHelpers.IsAcceptedInVanillaAnySlot(item)
                && ApiHelpers.TryFindSlotIndex(__instance, ApiHelpers.BackWeaponSlotType, out int backSlotIndex)
                && ApiHelpers.SafeGetItemAt(__instance, backSlotIndex) == null
                && __instance.FindIndices(item).Any(idx =>
                    ApiHelpers.SafeGetSlotType(__instance, idx, out InvSlotType heldSlotType)
                    && (heldSlotType == InvSlotType.LeftHand || heldSlotType == InvSlotType.RightHand)))
            {
                __instance.TryPutItem(item, backSlotIndex, true, false, owner, true, false, true);
                return false;
            }

            return true;
        }
    }

    // Pose/leve ApiHelpers.IsRestoringInventory autour de
    // Inventory.ApplyReceivedState -- voir le commentaire sur ce champ
    // pour le pourquoi (bug rapporte par un joueur : tous les objets
    // equipes au sol, uniquement en multijoueur). Methode non recursive
    // (confirme via Cecil, simple boucle a plat).
    // 2026-12-07 -- deux durcissements (meme pattern que le compteur de
    // SpawnInventoryItemsRecursive plus bas) :
    //  1) compteur de profondeur au lieu d'un simple bool : coute nul et
    //     couvre tout appel imbrique (ou qu'un autre point d'entree ait
    //     deja active le flag) -- la fin d'un appel imbrique ne doit pas
    //     remettre IsRestoringInventory a false pendant que l'appel
    //     exterieur place encore le reste de l'inventaire.
    //  2) Finalizer au lieu de Postfix : un Postfix ne s'execute JAMAIS si
    //     l'appel original leve une exception ; IsRestoringInventory
    //     restait alors bloque a true, et chaque TryPutItem Ulterieur vers
    //     un emplacement gere occupe finissait en Drop() -- y compris lors
    //     d'un simple ramassage du joueur (l'objet retombait au sol une
    //     seconde apres avoir ete pris en main). Le Finalizer s'execute
    //     comme un finally, exception ou non.
    [HarmonyPatch(typeof(Inventory), nameof(Inventory.ApplyReceivedState))]
    static class Patch_ApplyReceivedState_ReentranceFlag
    {
        private static int depth = 0;

        static void Prefix()
        {
            depth++;
            ApiHelpers.IsRestoringInventory = true;
        }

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

    // Meme garde-fou pour Item.ReadSpawnData : si l'inventaire est en cours
    // de restauration a la lecture d'un spawn reseau, on active
    // IsRestoringInventory pendant la duree de l'appel. Meme durcissement
    // que ci-dessus (compteur de profondeur + Finalizer) : les conteneurs
    // (ceintures, gilets a compartiments...) peuvent faire appel a cette
    // methode de maniere imbriquee, et surtout un Postfix ne s'execute pas
    // si l'appel original leve une exception -- le flag restait bloque a
    // true et tout TryPutItem Ulterieur sur un emplacement occupe finissait
    // en Drop() de l'objet.
    [HarmonyPatch(typeof(Item), nameof(Item.ReadSpawnData))]
    static class Patch_ReadSpawnData_ReentranceFlag
    {
        private static int depth = 0;

        static void Prefix()
        {
            depth++;
            ApiHelpers.IsRestoringInventory = true;
        }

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

    // TROISIEME point d'entree (les deux precedents n'ont pas suffi --
    // le joueur a reteste a l'identique, munitions de bandoliere toujours
    // perdues). Trouve en cherchant, via Cecil, TOUS les appelants de
    // TryPutItem/PutItem plutot qu'en devinant a nouveau : Character.
    // SpawnInventoryItemsRecursive(Inventory, ContentXElement, List
    // d'Item) est ce qui restaure REELLEMENT l'inventaire d'un membre
    // d'equipage sauvegarde a la reprise d'une campagne (CharacterInfo.
    // InventoryData -> CrewManager.InitRound -> InitializeCharacter ->
    // SpawnInventoryItems -> celle-ci) -- ReadSpawnData (patch
    // precedent) sert a autre chose (spawns synchronises en cours de
    // manche), jamais appele pour cette restauration-la. Meme cause que
    // les deux fois precedentes (notre verification d'eligibilite/de
    // trou renvoie la main a la logique native des qu'un emplacement
    // reserve n'est pas encore reconnu, qui elle ne sait pas placer
    // l'objet dans un emplacement custom et le perd sans filet de
    // rattrapage) : voir Patch_ReadSpawnData_ReentranceFlag ci-dessus
    // pour le detail du mecanisme.
    // Recursive (confirme via Cecil : elle s'appelle elle-meme pour les
    // conteneurs imbriques) -- contrairement a ApplyReceivedState/
    // ReadSpawnData ci-dessus, un simple bool ne suffit PAS ici : la fin
    // d'un appel imbrique remettrait IsRestoringInventory a false alors
    // que l'appel exterieur n'a pas fini de placer le reste de
    // l'inventaire. Compteur de profondeur.
    [HarmonyPatch(typeof(Character), nameof(Character.SpawnInventoryItemsRecursive))]
    static class Patch_SpawnInventoryItemsRecursive_ReentranceFlag
    {
        private static int depth = 0;

        static void Prefix()
        {
            depth++;
            ApiHelpers.IsRestoringInventory = true;
        }

        // 2026-12-07 -- Finalizer au lieu de Postfix : si l'appel original
        // leve une exception en plein placement, un Postfix ne s'execute
        // jamais et "depth" restait > 0 -- IsRestoringInventory bloque a
        // true pour le reste de la partie, et chaque TryPutItem Ulterieur
        // vers un emplacement gere occupe finissait en Drop() (voir le
        // commentaire de Patch_ApplyReceivedState_ReentranceFlag). Le
        // Finalizer s'execute comme un finally.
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

    // Filet de securite final : place directement l'objet au relachement
    // de la souris si jamais le chemin natif (qui passe par TryPutItem
    // ci-dessus de toute facon) ne s'en charge pas.
    [HarmonyPatch(typeof(Inventory), nameof(Inventory.UpdateDragging))]
    static class Patch_UpdateDragging
    {
        static bool Prefix()
        {
            if (ApiHelpers.IsSubEditorOutsideWiringMode()) { return true; }
            if (Inventory.DraggingItems == null || Inventory.DraggingItems.Count == 0) { return true; }
            if (!PlayerInput.PrimaryMouseButtonReleased()) { return true; }

            Vector2 mousePos = PlayerInput.MousePosition;

            foreach (Character character in ApiHelpers.GetDisplayedCharacters())
            {
                CharacterInventory inventory = character?.Inventory;
                if (inventory?.SlotTypes == null || inventory.visualSlots == null) { continue; }
                int count = Math.Min(inventory.Capacity, Math.Min(inventory.SlotTypes.Length, inventory.visualSlots.Length));

                for (int i = 0; i < count; i++)
                {
                    InvSlotType slotType = inventory.SlotTypes[i];
                    if (!ApiHelpers.RequiresCustomPositioning(inventory, slotType)) { continue; }
                    // 2026-09-13 -- emplacement de stockage CACHE : jamais une cible
                    // de depot. Sans ce test, pendant une saisie ou seul le panneau
                    // du corps etait visible, nos emplacements invisibles se
                    // superposaient au sien et un objet depose disparaissait dans
                    // notre propre stockage sans qu on le voie.

                    VisualSlot slot = inventory.visualSlots[i];
                    if (slot == null) { continue; }

                    if (!ApiHelpers.TryGetTargetRect(inventory, slot, i, slotType, out Rectangle rect)) { continue; }
                    rect.Inflate(5, 5);
                    if (!rect.Contains(mousePos)) { continue; }

                    List<Item> draggedItems = new List<Item>(Inventory.DraggingItems);
                    Inventory[] parentsBefore = new Inventory[draggedItems.Count];
                    int[] indicesBefore = new int[draggedItems.Count];
                    for (int d = 0; d < draggedItems.Count; d++)
                    {
                        parentsBefore[d] = draggedItems[d].ParentInventory;
                        indicesBefore[d] = parentsBefore[d]?.FindIndex(draggedItems[d]) ?? -1;
                    }

                    bool placedAny = false;
                    foreach (Item item in draggedItems)
                    {
                        if (inventory.TryPutItem(item, i, true, true, character, true, false))
                        {
                            placedAny = true;
                        }
                    }

                    if (placedAny)
                    {
                        // 2026-09-13 -- sons de deplacement (rapport Ikaros_HD :
                        // "la plupart des sons ne sont pas revenus"). Confirme
                        // sur la source du jeu : ce Prefix saute entierement
                        // Inventory.UpdateDragging vanilla, qui est justement ou
                        // le jeu joue PickItem au depot. On reproduit donc son
                        // HandleInventorySlotDrop : surbrillance blanche + son,
                        // une seule fois, et seulement si quelque chose a
                        // reellement bouge (vanilla reste silencieux quand on
                        // repose l'objet a sa place d'origine). Les depots
                        // refuses retombent sur vanilla, qui joue PickItemFail.
                        bool movedAny = false;
                        for (int d = 0; d < draggedItems.Count && !movedAny; d++)
                        {
                            Inventory parentNow = draggedItems[d].ParentInventory;
                            movedAny = parentNow != parentsBefore[d]
                                || (parentNow != null && parentNow.FindIndex(draggedItems[d]) != indicesBefore[d]);
                        }
                        if (movedAny)
                        {
                            slot.ShowBorderHighlight(Color.White, 0.1f, 0.4f);
                            SoundPlayer.PlayUISound(GUISoundType.PickItem);
                        }
                        Inventory.DraggingItems.Clear();
                        return false;
                    }
                }
            }

            return true;
        }
    }

    // --- La VRAIE cause, trouvee en lisant Inventory.UpdateSlot lui-meme
    // ---
    // Inventory.UpdateSlot (methode PRIVEE qui gere reellement le clic
    // pour COMMENCER un glisser-depose : c'est elle qui remplit
    // DraggingItems) calcule elle-meme sa zone cliquable ainsi :
    //   Rectangle interactRect = slot.InteractRect;
    //   interactRect.Location += slot.DrawOffset.ToPoint();
    //   bool mouseOn = interactRect.Contains(souris) && ... && IsMouseOnInventory;
    // Elle lit donc slot.DrawOffset DIRECTEMENT. Notre code ne met a jour
    // DrawOffset que dans Patch_DrawSlot (Prefix de Inventory.DrawSlot),
    // qui s'execute pendant le RENDU -- alors qu'UpdateSlot s'execute
    // pendant la MISE A JOUR, structurellement AVANT le rendu de cette
    // meme frame. Résultat : au moment precis ou UpdateSlot verifie si on
    // clique sur l'emplacement, DrawOffset n'a PAS ENCORE ete recalcule
    // pour cette frame -- la zone cliquable reste bloquee sur sa toute
    // derniere valeur (souvent la position NATIVE, tres eloignee), ce qui
    // empeche wholesale de commencer un glisser-depose sur nos
    // emplacements. C'est pour ca que le petit bouton "desequiper" (zone
    // cliquable separee, EquipButtonRect) continuait de fonctionner alors
    // que le glisser-depose etait bloque.
    // Premier essai : recalculer DrawOffset dans un Prefix de
    // CharacterInventory.Update (avant l'appel a UpdateSlot). Insuffisant
    // -- le code natif de Update() repositionne/recree potentiellement les
    // emplacements APRES notre Prefix mais AVANT d'appeler UpdateSlot,
    // ecrasant notre valeur entre-temps. Le vrai correctif : patcher
    // UpdateSlot lui-meme (methode protegee, mais Harmony patche par nom
    // quelle que soit la visibilite) -- c'est le point le plus tardif
    // possible avant le calcul du clic pour CE emplacement precis, donc
    // plus aucune fenetre ou du code natif peut nous devancer.
    [HarmonyPatch(typeof(Inventory), "UpdateSlot")]
    static class Patch_UpdateSlot_FreshOffset
    {
        static void Prefix(Inventory __instance, VisualSlot slot, int slotIndex)
        {
            if (ApiHelpers.IsSubEditorOutsideWiringMode()) { return; }
            if (!(__instance is CharacterInventory characterInventory)) { return; }
            if (!ApiHelpers.SafeGetSlotType(characterInventory, slotIndex, out InvSlotType slotType)) { return; }
            if (!ApiHelpers.RequiresCustomPositioning(characterInventory, slotType)) { return; }

            ApiHelpers.ApplyTargetPosition(characterInventory, slot, slotIndex, slotType);
        }
    }

    // Historique : trois tentatives de decalage de la barre de raccourcis
    // directement via un Prefix de UpdateSlot (modifiant Rect, puis
    // DrawOffset+InteractRect, puis InteractRect seul) ont toutes echoue
    // (emplacements empiles, ou zone cliquable decalee par rapport a
    // l'affichage). La cause reelle : l'IL de DrawSlot montre que le
    // DESSIN utilise Rect+DrawOffset, alors que l'IL de UpdateSlot montre
    // que le CLIC utilise InteractRect+DrawOffset -- deux formules
    // distinctes, impossibles a synchroniser en ne touchant qu'une seule
    // phase (Update OU Draw). Solution retenue : ApiHelpers.
    // TryGetSingleCharacterHotbarPosition, integree au pipeline existant
    // ApplyTargetPosition/RequiresCustomPositioning (deja utilise et
    // fiable pour nos propres emplacements geres), qui ecrit le MEME
    // Rectangle cible dans Rect ET InteractRect a la fois pendant
    // UpdateSlot (clic) et DrawSlot (affichage) -- voir plus haut.

    // Racine du probleme confirmee par pile d'appels reelle (Sprite.Draw
    // <- CharacterInventory.DrawOwn <- CharacterHUD.Draw) puis par
    // l'utilisateur (glisser-depose/clic droit/survol deja fonctionnels a
    // la position native) : l'indicateur "objet tenu en main" (Main
    // gauche/droite) est un VRAI VisualSlot interactif -- pas un simple
    // dessin. Mais CharacterInventory.HideSlot le masque en PERMANENCE
    // (confirme par diagnostic, meme sans emplacement Any correspondant),
    // ce qui fait que UpdateSlot ET DrawSlot ne sont JAMAIS appeles pour
    // les index 5/6 -- impossible de se brancher sur Patch_UpdateSlot_
    // FreshOffset / Patch_DrawSlot (ils ne se declenchent que si la
    // methode d'origine est reellement appelee).
    //
    // Deux volets, comme pour tous nos emplacements geres :
    // 1) RequiresCustomPositioning reconnait desormais LeftHand/RightHand
    //    (voir plus haut) -- Patch_UpdateDragging, Patch_InventoryMouseCursor
    //    et Patch_RefreshMouseOnInventory recalculent TryGetTargetRect
    //    eux-memes a chaque appel, SANS jamais consulter HideSlot : glisser-
    //    depose/survol/curseur trouvent donc deja la bonne zone a la
    //    nouvelle position sans rien faire de plus.
    // 2) Pour l'AFFICHAGE (DrawOwn lit directement Rect/DrawOffset, pas
    //    TryGetTargetRect), on synchronise nous-memes ces deux emplacements
    //    a chaque frame, comme Patch_ManagedItemVisualSync le fait deja
    //    pour Ceinture/Gilet/etc -- meme mecanisme, meme fiabilite
    //    eprouvee, qu'ils soient caches ou non.
    [HarmonyPatch(typeof(CharacterHUD), nameof(CharacterHUD.Draw))]
    static class Patch_HandSlotPositionSync
    {
        private static readonly InvSlotType[] HandTypes = { InvSlotType.LeftHand, InvSlotType.RightHand };

        static void Prefix(Character character)
        {
            if (character == null || character != Character.Controlled) { return; }
            SyncCharacter(character);
        }

        private static void SyncCharacter(Character character)
        {
            CharacterInventory inventory = character?.Inventory;
            InvSlotType[] slotTypes = inventory?.SlotTypes;
            if (inventory?.visualSlots == null || slotTypes == null) { return; }

            int count = Math.Min(inventory.Capacity, Math.Min(slotTypes.Length, inventory.visualSlots.Length));
            for (int i = 0; i < count; i++)
            {
                if (Array.IndexOf(HandTypes, slotTypes[i]) < 0) { continue; }

                VisualSlot slot = inventory.visualSlots[i];
                if (slot == null) { continue; }

                ApiHelpers.ApplyTargetPosition(inventory, slot, i, slotTypes[i]);
            }
        }
    }

    // Curseur en forme de main au survol : encore un troisieme endroit
    // (Inventory.GetInventoryMouseCursor) qui lit slot.InteractRect SANS
    // ajouter DrawOffset -- ce qui explique pourquoi le curseur ne change
    // jamais au-dessus de nos emplacements. Purement cosmetique (ne
    // bloque pas le glisser-depose en lui-meme), mais corrige pour
    // coherence et parce que c'est un bon indicateur visuel de "cet
    // emplacement est bien reconnu".
    [HarmonyPatch(typeof(Inventory), nameof(Inventory.GetInventoryMouseCursor))]
    static class Patch_InventoryMouseCursor
    {
        static void Postfix(ref CursorState __result)
        {
            if (ApiHelpers.IsSubEditorOutsideWiringMode()) { return; }
            if (__result != CursorState.Default) { return; }

            Vector2 mousePos = PlayerInput.MousePosition;

            foreach (Character character in ApiHelpers.GetDisplayedCharacters())
            {
                CharacterInventory inventory = character?.Inventory;
                if (inventory?.SlotTypes == null || inventory.visualSlots == null) { continue; }
                int count = Math.Min(inventory.Capacity, Math.Min(inventory.SlotTypes.Length, inventory.visualSlots.Length));

                for (int i = 0; i < count; i++)
                {
                    InvSlotType slotType = inventory.SlotTypes[i];
                    if (!ApiHelpers.RequiresCustomPositioning(inventory, slotType)) { continue; }
                    if (inventory.HideSlot(i)) { continue; }

                    VisualSlot slot = inventory.visualSlots[i];
                    if (slot == null) { continue; }

                    if (!ApiHelpers.TryGetTargetRect(inventory, slot, i, slotType, out Rectangle rect)) { continue; }
                    rect.Inflate(5, 5);
                    if (rect.Contains(mousePos))
                    {
                        __result = CursorState.Hand;
                        return;
                    }
                }
            }
        }
    }

    // Filet de securite complementaire : IsMouseOnInventory (verifie par
    // HUD.CloseHUD pour savoir si un clic doit fermer la fenetre) a le
    // meme probleme via Inventory.DetermineMouseOnInventory, qui lit
    // slot.InteractRect SANS jamais ajouter DrawOffset, meme apres notre
    // correctif ci-dessus. On la corrige ici aussi, au cas ou.
    [HarmonyPatch(typeof(Inventory), nameof(Inventory.RefreshMouseOnInventory))]
    static class Patch_RefreshMouseOnInventory
    {
        internal static readonly MethodInfo SetIsMouseOnInventoryMethod =
            typeof(Inventory).GetProperty(nameof(Inventory.IsMouseOnInventory), BindingFlags.Public | BindingFlags.Static)
                ?.GetSetMethod(nonPublic: true);

        static void Postfix()
        {
            if (ApiHelpers.IsSubEditorOutsideWiringMode()) { return; }
            if (Inventory.IsMouseOnInventory) { return; }
            if (SetIsMouseOnInventoryMethod == null) { return; }

            Vector2 mousePos = PlayerInput.MousePosition;

            foreach (Character character in ApiHelpers.GetDisplayedCharacters())
            {
                CharacterInventory inventory = character?.Inventory;
                if (inventory?.SlotTypes == null || inventory.visualSlots == null) { continue; }
                int count = Math.Min(inventory.Capacity, Math.Min(inventory.SlotTypes.Length, inventory.visualSlots.Length));

                for (int i = 0; i < count; i++)
                {
                    InvSlotType slotType = inventory.SlotTypes[i];
                    if (!ApiHelpers.RequiresCustomPositioning(inventory, slotType)) { continue; }
                    if (inventory.HideSlot(i)) { continue; }

                    VisualSlot slot = inventory.visualSlots[i];
                    if (slot == null) { continue; }

                    if (!ApiHelpers.TryGetTargetRect(inventory, slot, i, slotType, out Rectangle rect)) { continue; }
                    rect.Inflate(5, 5);
                    if (rect.Contains(mousePos))
                    {
                        SetIsMouseOnInventoryMethod.Invoke(null, new object[] { true });
                        return;
                    }
                }
            }
        }
    }

    [HarmonyPatch(typeof(Inventory), nameof(Inventory.DrawSlot))]
    static class Patch_DrawSlot
    {
        static void Prefix(Inventory inventory, VisualSlot slot, int slotIndex, InvSlotType type)
        {
            if (!(inventory is CharacterInventory characterInventory)) { return; }
            if (ApiHelpers.IsSubEditorOutsideWiringMode()) { return; }
            if (slot == null || slotIndex < 0 || slotIndex >= characterInventory.Capacity) { return; }

            if (ApiHelpers.RequiresCustomPositioning(characterInventory, type))
            {
                ApiHelpers.ApplyTargetPosition(characterInventory, slot, slotIndex, type);
            }
        }
    }

    // --- Affichage visuel des lunettes sur le personnage ---
    // Wearable.Equip(character) -- la methode native qui accroche le
    // sprite de l'objet sur le membre du personnage -- refuse de faire
    // quoi que ce soit tant que l'objet n'est pas physiquement dans un des
    // emplacements que L'OBJET LUI-MEME declare (son propre composant
    // Wearable, slots="Any,Head" pour nos trois lunettes) : elle verifie
    // CharacterInventory.IsInLimbSlot(item, Head) et s'arrete net si c'est
    // faux. Notre nouvel emplacement (1024) n'a evidemment aucune raison
    // d'y figurer.
    // Plutot que de reimplementer a la main toute la logique d'attache de
    // sprite (fragile, plusieurs champs prives), on triche sur CETTE
    // verification precise : IsInLimbSlot(item, Head) renvoie desormais
    // vrai pour nos trois lunettes des qu'elles sont dans notre
    // emplacement dedie -- Equip()/Unequip() executent alors leur vraie
    // logique native normalement, sans aucune replication de code.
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

    // Le jeu n'appelle Wearable.Equip()/Unequip() automatiquement que pour
    // les emplacements d'equipement qu'IL connait -- jamais pour notre
    // emplacement 1024. On appelle donc ces methodes nous-memes, chaque
    // frame, uniquement quand l'objet present dans l'emplacement lunettes
    // vient de changer (pas a chaque frame pour rien).
    [HarmonyPatch(typeof(CharacterHUD), nameof(CharacterHUD.Draw))]
    static class Patch_GlassesVisualSync
    {
        // Voir Patch_ManagedItemVisualSync : meme raison de suivre aussi
        // l'allie actuellement affiche (saisi ou soigne), cle par
        // personnage pour ne pas melanger les lunettes de deux personnages
        // differents.
        private static readonly Dictionary<Character, Item> currentlyEquippedGlasses = new Dictionary<Character, Item>();

        static void Postfix(Character character)
        {
            if (character == null || character != Character.Controlled) { return; }

            SyncCharacter(character);

            Character other = CharacterHealth.OpenHealthWindow?.Character ?? character.SelectedCharacter;
            if (other != null && other != character)
            {
                SyncCharacter(other);
            }
        }

        private static void SyncCharacter(Character character)
        {
            if (character?.Inventory == null) { return; }

            Item glassesInSlot = ApiHelpers.TryFindSlotIndex(character.Inventory, ApiHelpers.GlassesSlotType, out int glassesIndex)
                ? ApiHelpers.SafeGetItemAt(character.Inventory, glassesIndex)
                : null;

            currentlyEquippedGlasses.TryGetValue(character, out Item previous);
            if (glassesInSlot == previous) { return; }

            // Rapport de bug joueur (scanner de sante range dans
            // l'emplacement Lunettes n'affichait plus les constantes des
            // coequipiers -- initialement classe "pas notre bug", tenu
            // pour une interaction avec un autre mod) : les trois objets
            // geres par cet emplacement (scanner de sante, lunettes
            // d'electricien, lunettes thermiques -- voir ApiHelpers.
            // IsGlassesItem) portent TOUS, en plus de leur Wearable, un
            // second composant INDEPENDANT StatusHUD (confirme sur les
            // trois dans le XML source du jeu) qui gere lui-meme son
            // propre cycle equipe/deseequipe (Equip(Character)/
            // Unequip(Character), champ prive "equipper" distinct de
            // Wearable) -- c'est LUI qui decide d'afficher ou non la
            // vue d'ensemble/le scanner thermique, pas Wearable. On ne
            // synchronisait jusqu'ici que Wearable : StatusHUD ne
            // recevait donc jamais l'appel Equip() qui l'active, meme
            // si l'objet etait visuellement bien porte.
            // 2026-09-13 -- ne jamais desequiper un objet deja passe dans
            // l'inventaire d'un AUTRE personnage : Unequip() agit sur l'etat
            // partage du composant (picker, IsActive, equipper) et casserait
            // le nouveau porteur. Le retrait normal est deja fait par
            // Item.Drop (Inventory.PutItem).
            if (previous != null && !Patch_OtherCharactersWornItemSync.IsInOtherCharacterInventory(previous, character))
            {
                previous.GetComponent<Wearable>()?.Unequip(character);
                previous.GetComponent<StatusHUD>()?.Unequip(character);
            }
            glassesInSlot?.GetComponent<Wearable>()?.Equip(character);
            glassesInSlot?.GetComponent<StatusHUD>()?.Equip(character);
            currentlyEquippedGlasses[character] = glassesInSlot;
        }

        // Personnages non affiches (joueurs distants, bots) -- voir
        // Patch_OtherCharactersWornItemSync. Detection de changement seule.
        internal static void SyncOtherCharacter(Character character)
        {
            SyncCharacter(character);
        }

        internal static void PruneRemovedCharacters()
        {
            List<Character> stale = null;
            foreach (Character key in currentlyEquippedGlasses.Keys)
            {
                if (key == null || key.Removed) { (stale ??= new List<Character>()).Add(key); }
            }
            if (stale == null) { return; }
            foreach (Character key in stale) { currentlyEquippedGlasses.Remove(key); }
        }
    }

    // --- Affichage visuel des objets de Ceinture / Armes dans le dos /
    // Gilet ---
    // Meme technique que pour les lunettes (Patch_IsInLimbSlot_Glasses) :
    // pour les objets qui ONT un composant Wearable natif (voir
    // ApiHelpers.ManagedItems, NativeWearableSlot non-null), on triche
    // sur IsInLimbSlot(item, leur propre emplacement declare -- Bag ou
    // OuterClothes selon l'objet) pour que leur vrai Equip()/Unequip()
    // natif s'execute normalement.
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

    // Meme principe que Patch_IsInLimbSlot_Managed, mais pour
    // Character.HasEquippedItem : Holdable.Equip() (utilise pour les
    // objets purement Holdable comme la lampe torche, voir
    // UseHoldableEquip) ne consulte PAS CharacterInventory.IsInLimbSlot
    // du tout -- il fait sa propre verification inline (SlotTypes[i].
    // HasFlag(...) + GetItemAt(i)), ce qui rendait notre triche sur
    // IsInLimbSlot invisible pour lui. On triche donc ici aussi,
    // directement sur la methode qu'il utilise reellement.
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
            // Uniquement les objets UseHoldableEquip (lampe torche) : les
            // objets a Wearable (natif ou synthetique) n'en ont jamais eu
            // besoin, et etendre la triche a HasEquippedItem pour EUX
            // aussi perturbait la logique native de ramassage automatique
            // (la ceinture-outil essayait de se placer dans le Sac avant
            // de se corriger toute seule).
            if (!def.UseHoldableEquip) { return; }
            if (def.NativeWearableSlot != slotType.Value) { return; }
            if (!ApiHelpers.IsInManagedSlot(item, def)) { return; }
            __result = true;
        }
    }

    // Racine reelle du bug "la bandoliere essaie de se placer dans
    // l'emplacement Sac a dos, sans succes, quand on clique gauche dessus
    // au sol alors qu'un sac a dos est deja equipe". Pickable.OnPicked
    // (Character,bool,bool) est le point d'entree PARTAGE par [E] (via
    // Holdable.OnPicked qui rappelle cette version de base) ET par
    // [Clic gauche] "Equiper" (Wearable n'a pas sa propre surcharge, donc
    // utilise directement celle-ci). Elle lit this.allowedSlots -- le
    // champ prive du composant Pickable en train d'etre ramasse -- pour
    // savoir dans quel(s) emplacement(s) chercher une place libre. Pour la
    // bandoliere, c'est le Wearable natif dont allowedSlots ne contient
    // QUE Bag (XML vanilla slots="Bag") : notre emplacement Gilet
    // personnalise n'y a jamais figure, donc des que Bag est deja occupe
    // (par un vrai sac a dos), plus aucune place libre n'est trouvee.
    // On complete ce champ juste avant que la methode originale ne le
    // lise, pour n'importe quel composant Pickable (Wearable ou Holdable)
    // d'un objet gere.
    [HarmonyPatch(typeof(Pickable), nameof(Pickable.OnPicked),
        new Type[] { typeof(Character), typeof(bool), typeof(bool) })]
    static class Patch_PickableOnPicked_AllowManagedSlot
    {
        static void Prefix(Pickable __instance)
        {
            Item item = __instance?.Item;
            if (!ApiHelpers.TryGetManagedItem(item, out var def)) { return; }

            // Exception Armes dans le dos (voir Patch_Item_AllowedSlots) :
            // ces objets ont deja un chemin natif valide (Holdable
            // RightHand+LeftHand), contrairement a la bandoliere/au sac a
            // dos qui EN ONT BESOIN pour se placer du tout. Les y ajouter
            // ici aussi les faisait gagner sur les mains au ramassage au
            // sol (E ou clic gauche "Equiper"), pour la meme raison
            // exacte. Le glisser-depose manuel reste possible : il ne lit
            // jamais ce champ.
            if (def.SlotType == ApiHelpers.BackWeaponSlotType) { return; }

            ApiHelpers.EnsurePickableAcceptsManagedSlot(__instance, def);
        }
    }

    // ============================================================
    // 2026-09-14 -- rapport Vortex : plantage serveur en rechargeant une
    // arme Enhanced Armaments apres l'avoir mise dans le dos. Cause et
    // preuve : voir ApiHelpers.SyntheticComponentsByItem. Pendant la
    // lecture et l'ecriture d'un evenement reseau de l'objet, ses
    // composants synthetiques (ajoutes par ce client seul) sont retires de
    // Item.components : le nombre de composants, donc la largeur en bits de
    // l'indice, redevient celui du serveur. Les composants synthetiques
    // etant ajoutes APRES ceux du prefab, les indices des vrais composants
    // sont identiques des deux cotes. GetComponent<T> lit componentsByType
    // (Item.cs), jamais modifie ici : un appel imbrique pendant la lecture
    // voit toujours le Wearable et n'en recree pas un second. Le Finalizer
    // les remet en place meme si la lecture leve une exception.
    // ============================================================
    [HarmonyPatch]
    static class Patch_ItemNetEvent_HideSyntheticComponents
    {
        static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(Item), nameof(Item.ClientEventRead),
                new Type[] { typeof(Barotrauma.Networking.IReadMessage), typeof(float) });
            yield return AccessTools.Method(typeof(Item), nameof(Item.ClientEventWrite),
                new Type[] { typeof(Barotrauma.Networking.IWriteMessage), typeof(Barotrauma.Networking.NetEntityEvent.IData) });
        }

        static void Prefix(Item __instance, out List<(int Index, ItemComponent Component)> __state)
        {
            __state = null;
            try
            {
                __state = ApiHelpers.DetachSyntheticComponents(__instance);
            }
            catch (Exception ex)
            {
                LuaCsLogger.Log($"[API] Echec du masquage des composants synthetiques ({__instance?.Prefab?.Identifier}) : {ex}");
            }
        }

        static Exception Finalizer(Exception __exception, Item __instance, List<(int Index, ItemComponent Component)> __state)
        {
            try
            {
                ApiHelpers.ReattachSyntheticComponents(__instance, __state);
            }
            catch (Exception ex)
            {
                LuaCsLogger.Log($"[API] Echec de la remise en place des composants synthetiques ({__instance?.Prefab?.Identifier}) : {ex}");
            }
            return __exception;
        }
    }


    // Filet de securite general contre la destruction silencieuse d'un
    // objet ramasse (rapport Lem'Nade du 2026-09-11 -- chaine complete
    // detaillee dans Patch_PutItem_RedirectManagedFromBag).
    //
    // Pickable.OnPicked fait aveuglement confiance au bool renvoye par
    // CharacterInventory.TryPutItem : des qu'il vaut true, il execute
    // "item.body.Enabled = false" sur l'objet ramasse. Or ce true signifie
    // seulement que vanilla a APPELE le PutItem (void) correspondant, pas
    // qu'il a abouti -- n'importe quel correctif qui bloque ce PutItem (le
    // notre comme celui d'un autre mod) transforme donc l'objet en
    // fantome : plus dans aucun inventaire, et sans corps physique, donc
    // invisible et impossible a ramasser.
    //
    // On verifie donc apres coup l'invariant que vanilla suppose : si le
    // ramassage est annonce reussi, l'objet DOIT etre dans un inventaire.
    // Sinon on le repose proprement au sol pres du personnage (Item.Drop
    // reactive IsActive et le corps physique).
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

            if (GameMain.NetworkMember != null && GameMain.NetworkMember.IsClient) { return; }

            LuaCsLogger.Log("[API C#] Ramassage annonce reussi alors que l'objet '"
                + item.Prefab?.Identifier.Value
                + "' n'est dans aucun inventaire -- repose au sol pour ne pas le perdre.");
            item.Drop(picker);
        }
    }

    // Comme pour les lunettes, le jeu n'appelle jamais Equip()/Unequip()
    // tout seul pour nos emplacements inedits -- on le fait nous-memes
    // pour chacun des trois nouveaux emplacements, uniquement quand
    // l'objet present change.
    //
    // Synchronise aussi l'ALLIE actuellement affiche a l'ecran (saisi ou
    // soigne), pas seulement Character.Controlled : en solo, personne
    // d'autre n'appelle jamais Equip() pour lui (contrairement au
    // multijoueur ou son propre client s'en charge), donc son gilet/sa
    // ceinture/son arme dans le dos ne se dessinaient jamais tant qu'on ne
    // le regardait qu'a travers ce patch limite au joueur local. Cle
    // (Character, index) plutot que juste l'index : deux personnages
    // affiches simultanement peuvent avoir des objets differents dans le
    // meme emplacement.
    [HarmonyPatch(typeof(CharacterHUD), nameof(CharacterHUD.Draw))]
    static class Patch_ManagedItemVisualSync
    {
        private static readonly InvSlotType[] TrackedSlotTypes =
        {
            ApiHelpers.BeltSlotType, ApiHelpers.BackWeaponSlotType, ApiHelpers.VestSlotType,
            ApiHelpers.FlashlightSlotType
        };
        private static readonly Dictionary<(Character, InvSlotType), Item> currentlyEquipped = new Dictionary<(Character, InvSlotType), Item>();

        static void Postfix(Character character)
        {
            if (character == null || character != Character.Controlled) { return; }

            SyncCharacter(character);

            Character other = CharacterHealth.OpenHealthWindow?.Character ?? character.SelectedCharacter;
            if (other != null && other != character)
            {
                SyncCharacter(other);
            }
        }

        private static void SyncCharacter(Character character, bool reequipEveryFrame = true, bool isOtherCharacter = false)
        {
            if (character?.Inventory == null) { return; }

            foreach (InvSlotType trackedType in TrackedSlotTypes)
            {
                if (!ApiHelpers.TryFindSlotIndex(character.Inventory, trackedType, out int slotIndex)) { continue; }

                var key = (character, trackedType);
                Item current = ApiHelpers.SafeGetItemAt(character.Inventory, slotIndex);
                currentlyEquipped.TryGetValue(key, out Item previous);

                bool changed = current != previous;
                if (changed)
                {
                    // 2026-09-13 -- voir Patch_GlassesVisualSync : jamais
                    // d'Unequip sur un objet deja dans l'inventaire d'un AUTRE
                    // personnage.
                    if (previous != null && ApiHelpers.TryGetManagedItem(previous, out var prevDef)
                        && !Patch_OtherCharactersWornItemSync.IsInOtherCharacterInventory(previous, character))
                    {
                        if (prevDef.UseHoldableEquip)
                        {
                            if (!isOtherCharacter) { previous.GetComponent<Holdable>()?.Unequip(character); }
                        }
                        else
                        {
                            previous.GetComponent<Wearable>()?.Unequip(character);
                        }
                    }
                    currentlyEquipped[key] = current;
                }

                // Reequipe a CHAQUE frame, pas seulement au changement :
                // si un systeme natif reconstruit WearingItems a partir
                // du contenu reel des emplacements vanilla, un seul appel
                // a Equip() au moment du changement ne survivrait qu'une
                // frame avant d'etre efface par cette reconstruction.
                // Autres personnages : seulement au changement ou lors du
                // rafraichissement periodique (reequipEveryFrame = true).
                if (!reequipEveryFrame && !changed) { continue; }

                if (current != null && ApiHelpers.TryGetManagedItem(current, out var currentDef))
                {
                    if (currentDef.UseHoldableEquip)
                    {
                        // Exclu pour les autres personnages : Holdable.Equip
                        // deplace et active le corps physique de l'objet.
                        if (isOtherCharacter) { continue; }
                        ApiHelpers.EnsureHoldableAcceptsManagedSlot(current, currentDef);
                        current.GetComponent<Holdable>()?.Equip(character);
                    }
                    else
                    {
                        Holdable currentHoldable = current.GetComponent<Holdable>();
                        if (currentHoldable != null && currentHoldable.IsActive && !character.HeldItems.Contains(current))
                        {
                            currentHoldable.Unequip(character);
                        }
                        ApiHelpers.EnsureSyntheticWearable(current, currentDef);
                        current.GetComponent<Wearable>()?.Equip(character);
                    }
                }
            }
        }

        private static readonly Dictionary<Character, double> nextOtherRefreshTime = new Dictionary<Character, double>();
        private const double OtherCharacterRefreshInterval = 1.0;

        // Rafraichissement de securite une fois par seconde :
        // ApiHelpers.RefreshVestSortWhenSuitJustEquipped retire les sprites
        // du Gilet quand une combinaison est equipee et compte sur un
        // reequipement.
        internal static void SyncOtherCharacter(Character character)
        {
            double now = Timing.TotalTime;
            nextOtherRefreshTime.TryGetValue(character, out double due);
            bool refresh = now >= due;
            if (refresh) { nextOtherRefreshTime[character] = now + OtherCharacterRefreshInterval; }
            SyncCharacter(character, reequipEveryFrame: refresh, isOtherCharacter: true);
        }

        internal static void PruneRemovedCharacters()
        {
            List<(Character, InvSlotType)> staleKeys = null;
            foreach ((Character, InvSlotType) key in currentlyEquipped.Keys)
            {
                if (key.Item1 == null || key.Item1.Removed) { (staleKeys ??= new List<(Character, InvSlotType)>()).Add(key); }
            }
            if (staleKeys != null) { foreach ((Character, InvSlotType) key in staleKeys) { currentlyEquipped.Remove(key); } }

            List<Character> staleCharacters = null;
            foreach (Character c in nextOtherRefreshTime.Keys)
            {
                if (c == null || c.Removed) { (staleCharacters ??= new List<Character>()).Add(c); }
            }
            if (staleCharacters != null) { foreach (Character c in staleCharacters) { nextOtherRefreshTime.Remove(c); } }
        }
    }

    // 2026-09-13 -- rapport Niko is cute! (multijoueur, 2026-09-06) : "seul
    // l'hote peut porter des lunettes, et les autres ne voient pas les
    // lunettes sur l'hote". Confirme sur la source du jeu : l'etat porte
    // d'un Wearable (Limb.WearingItems) n'est JAMAIS replique, chaque
    // client le reconstruit. Vanilla le fait dans CharacterInventory.
    // TryPutItem (PutItem puis item.Equip), appele pour TOUT personnage par
    // Inventory.ApplyReceivedState. Nos branches de Patch_TryPutItem_Index
    // ne font que PutItem, et les patches HUD ne traitent que
    // Character.Controlled et l'allie affiche. Sur chaque machine, les
    // lunettes (et ceinture, gilet...) des AUTRES joueurs et des bots
    // n'etaient donc jamais dessinees. Character.Update tourne pour chaque
    // personnage cote client : detection de changement pour tous les
    // AUTRES personnages. Couvre aussi les bots en solo.
    [HarmonyPatch(typeof(Character), nameof(Character.Update))]
    static class Patch_OtherCharactersWornItemSync
    {
        private static double nextPruneTime;
        private static double lastErrorLogTime = -999.0;

        static void Postfix(Character __instance)
        {
            try
            {
                Character character = __instance;
                if (character == null || character.Removed) { return; }

                Character controlled = Character.Controlled;
                if (character == controlled) { return; }
                Character displayedAlly = CharacterHealth.OpenHealthWindow?.Character ?? controlled?.SelectedCharacter;
                if (character == displayedAlly) { return; }

                CharacterInventory inventory = character.Inventory;
                if (inventory == null || !ApiHelpers.TryFindSlotIndex(inventory, ApiHelpers.GlassesSlotType, out _)) { return; }

                Patch_GlassesVisualSync.SyncOtherCharacter(character);
                Patch_ManagedItemVisualSync.SyncOtherCharacter(character);

                double now = Timing.TotalTime;
                if (now >= nextPruneTime)
                {
                    nextPruneTime = now + 10.0;
                    Patch_GlassesVisualSync.PruneRemovedCharacters();
                    Patch_ManagedItemVisualSync.PruneRemovedCharacters();
                }
            }
            catch (Exception ex)
            {
                double now = Timing.TotalTime;
                if (now - lastErrorLogTime < 5.0) { return; }
                lastErrorLogTime = now;
                LuaCsLogger.Log("[API C#] Echec synchro visuelle des objets portes (autre personnage) : " + ex);
            }
        }

        internal static bool IsInOtherCharacterInventory(Item item, Character character)
        {
            return item?.ParentInventory is CharacterInventory inventory
                && inventory.Owner is Character owner
                && owner != character;
        }
    }

    // La combinaison de plongee masque par defaut tout WearableSprite
    // porte sur le meme membre (voir ApiHelpers.ApplyDivingSuitVisibilityOverride
    // pour le mecanisme complet, confirme via IL). On intercepte
    // Wearable.Equip -- le point de passage UNIQUE, generique a TOUT
    // objet porte (natif vanilla comme Tete/Sac a dos, ou nos
    // emplacements geres via Patch_ManagedItemVisualSync ci-dessus) --
    // plutot qu'un point specifique a nos seuls emplacements, pour que
    // Casque/Sac a dos vanilla en beneficient aussi sans logique separee.
    [HarmonyPatch(typeof(Wearable), nameof(Wearable.Equip), new Type[] { typeof(Character), typeof(bool) })]
    static class Patch_DivingSuitVisibility
    {
        static void Postfix(Wearable __instance, Character __0)
        {
            ApiHelpers.ApplyDivingSuitVisibilityOverride(__instance, __0);
            // Voir ApiHelpers.RefreshVestSortWhenSuitJustEquipped :
            // residu cosmetique, uniquement Gilet, corrige automatiquement
            // quand la combinaison vient d'etre equipee.
            ApiHelpers.RefreshVestSortWhenSuitJustEquipped(__instance, __0);
        }
    }

    // Voir ApiHelpers.ShouldSkipDivingSuitAlphaClip : Limb.ApplyAlphaClip
    // decoupe visuellement (via shader) nos objets geres selon la
    // silhouette de la combinaison des qu'elle est portee -- constate en
    // jeu comme la vraie cause de la Ceinture/du Gilet totalement
    // invisibles (independant de CanBeHiddenByOtherWearables). Prefix qui
    // annule l'appel entier (return false) pour nos objets cibles, quel
    // que soit ce que fait exactement le shader.
    // ============================================================
    // 2026-09-15 -- rapport de l'utilisateur en jeu : ceinture a outils portee
    // avec un gilet et un sac a dos, elle change de profondeur par moments
    // (tantot devant le gilet, tantot derriere la combinaison).
    // Cause (Limb.cs, CalculateDrawParameters et la boucle de dessin) : la
    // profondeur d'un vetement vaut "profondeur du membre - depthStep", ou
    // depthStep = rang du sprite x 0.000001, retire une fois de plus pour un
    // objet qui accepte OuterClothes et quatre fois de plus pour un objet qui
    // accepte Bag. En vanilla, ceinture, sac a dos, gilet et combinaison ne
    // sont jamais portes ensemble ; avec nos emplacements ils le sont, et deux
    // sprites peuvent tomber EXACTEMENT sur la meme valeur (ex. ceinture au
    // rang 2 : 2x5 = 10 ; combinaison au rang 5 : 5x2 = 10). A profondeur
    // egale, le tri du SpriteBatch les ordonne au hasard selon le reste de la
    // scene : l'objet passe devant puis derriere.
    // Correctif : un decalage d'une fraction de pas, propre a chacun de nos
    // emplacements dedies. Il ne change jamais l'ordre de deux sprites qui
    // etaient deja distincts (ecart d'au moins un pas entier) et rend
    // impossible l'egalite exacte. Ceinture legerement devant, puis gilet,
    // puis arme dans le dos, puis lunettes.
    // ============================================================
    [HarmonyPatch(typeof(Limb), "CalculateDrawParameters")]
    static class Patch_ManagedWearableDepthTieBreak
    {
        private const float VanillaDepthStep = 0.000001f;

        static void Postfix(WearableSprite wearable, ref (Color FinalColor, Vector2 Origin, float Rotation, float Scale, float Depth) __result)
        {
            Item item = wearable?.WearableComponent?.Item;
            if (item == null || !(item.ParentInventory is CharacterInventory inventory)) { return; }

            float fraction;
            if (ApiHelpers.IsGlassesItem(item) && ApiHelpers.IsInGlassesSlot(item)) { fraction = 0.125f; }
            else if (ApiHelpers.TryGetManagedItem(item, out var def) && ApiHelpers.IsInManagedSlot(item, def))
            {
                if (def.SlotType == ApiHelpers.BeltSlotType) { fraction = 0.5f; }
                else if (def.SlotType == ApiHelpers.VestSlotType) { fraction = 0.375f; }
                else if (def.SlotType == ApiHelpers.BackWeaponSlotType) { fraction = 0.25f; }
                else { return; }
            }
            else { return; }

            __result.Depth -= fraction * VanillaDepthStep;
        }
    }

    [HarmonyPatch(typeof(Limb), "ApplyAlphaClip")]
    static class Patch_DivingSuitSkipAlphaClip
    {
        static bool Prefix(WearableSprite wearable)
        {
            return !ApiHelpers.ShouldSkipDivingSuitAlphaClip(wearable);
        }
    }

    // Touche de rechargement automatique (R fixe pour l'instant). On scrute
    // CharacterHUD.Draw pour rester strictement cote client et parce que
    // PlayerInput.KeyHit() n'est fiable que dans la boucle de rendu.
    [HarmonyPatch(typeof(CharacterHUD), nameof(CharacterHUD.Draw))]
    static class Patch_AutoReloadKey
    {
        private const double ReloadCooldownSeconds = 0.25;
        private static double nextAllowedReloadTime;

        static void Postfix(Character character)
        {
            if (character == null || character != Character.Controlled) { return; }
            if (character.Removed || character.IsDead || character.IsUnconscious) { return; }

            // Ne pas declencher le rechargement si un champ de texte a le
            // focus (chat, console, renommage...) -- GUITextBox.Select()/
            // Deselect() est le seul point d'ecriture de Subscriber dans
            // tout le jeu (confirme par IL), donc non-null == un champ de
            // texte capture activement le clavier, quel qu'il soit.
            if (GUI.KeyboardDispatcher.Subscriber != null) { return; }

            // Touche configurable (Parametres -> Mods -> Controles) si le
            // reglage a pu etre charge, repli sur R fixe sinon.
            bool pressed = ApiHelpers.ReloadKeySetting != null
                ? ApiHelpers.ReloadKeySetting.IsHit()
                : PlayerInput.KeyHit(Keys.R);
            if (!pressed) { return; }

            double now = Timing.TotalTime;
            if (now < nextAllowedReloadTime) { return; }
            nextAllowedReloadTime = now + ReloadCooldownSeconds;

            ApiHelpers.TryAutoReload(character);
        }
    }

    // Emplacement/lampes torches en general : historique des tentatives,
    // pour ne pas reessayer une piste deja invalidee.
    //   1. Toucher Holdable.IsActive -- CASSE : Holdable.Update() ne
    //      tourne plus, donc plus de suivi de position sur le
    //      personnage (l'objet se detache, semble disparaitre).
    //   2. Prefix qui bloque LightComponent.Update() entier quand
    //      eteint -- CASSE : SetLightSourceTransformProjSpecific() est
    //      aussi dans Update(), donc l'orientation du faisceau se fige
    //      des que bloque (mauvaise direction au rallumage).
    //   3. Vider IsActiveConditionals sur les deux LightComponent --
    //      CASSE PIRE : Item.Update() traite une liste de conditions
    //      VIDE comme "toutes satisfaites" en logique ET (vacuously
    //      true, confirme par IL) -- ca force IsActive=true en
    //      PERMANENCE au lieu de simplement arreter de le toucher.
    //   4. Etat par-objet (Dictionary<Item,bool>) -- fonctionnait pour
    //      une seule lampe a la fois, mais avec plusieurs lampes
    //      portees simultanement (emplacement dedie + main + montee sur
    //      arme tenue), chacune gardait son propre etat independant --
    //      contraire au comportement demande ("toutes allumees ou
    //      eteintes ensemble, sans decalage").
    // Fix retenu : un SEUL interrupteur global (ApiHelpers.
    // FlashlightMasterOn), reimpose EN CONTINU (a chaque image, apres
    // que l'original ait tourne integralement) a TOUTE lampe torche
    // geree actuellement "en jeu" pour le personnage (ApiHelpers.
    // IsFlashlightCurrentlyInPlay), via l'API PUBLIQUE LightComponent.
    // IsOn. Une lampe qui vient d'entrer en jeu (nouvellement
    // equipee/tenue/montee) adopte l'etat courant des la premiere image
    // suivante -- pas de "demarre eteinte" separe a gerer, l'enforcement
    // continu s'en charge tout seul.

    // Reimpose FlashlightMasterOn A CHAQUE IMAGE, en Postfix (pas
    // Prefix) de LightComponent.Update() -- donc APRES que l'original
    // ait tourne integralement (orientation du faisceau, cible IA, tout
    // reste synchronise normalement) et APRES qu'Item.Update() ait pu
    // reecrire IsActive d'apres les conditions de la pile. set_IsOn ne
    // fait rien QUE SI isOn ET IsActive correspondent DEJA a la valeur
    // demandee -- des qu'Item.Update() vient de decaler IsActive, cet
    // appel redevient un vrai changement d'etat et rappelle
    // SetLightSourceState(...) avec la bonne valeur, ecrasant la
    // decision prise ce frame-la. Toute lampe geree qui n'est PAS
    // actuellement en jeu pour le personnage (rangee, au sol, tenue par
    // un PNJ...) est explicitement forcee eteinte, quel que soit
    // FlashlightMasterOn.
    [HarmonyPatch(typeof(LightComponent), nameof(LightComponent.Update))]
    static class Patch_FlashlightEnforceStateEveryFrame
    {
        static void Postfix(LightComponent __instance)
        {
            Item item = __instance?.Item;
            if (item == null) { return; }
            if (!ApiHelpers.TryGetManagedItem(item, out var def) || def.SlotType != ApiHelpers.FlashlightSlotType) { return; }

            bool desired = ApiHelpers.ShouldFlashlightBeOn(item);
            if (__instance.IsOn != desired || __instance.IsActive != desired)
            {
                __instance.IsOn = desired;
            }
        }
    }

    // Supprime specifiquement le StatusEffect type="OnActive" de drain de
    // pile (le seul declare dans le <Holdable> de la lampe torche, voir
    // tools.xml) quand l'objet est eteint OU pas actuellement en jeu --
    // sans toucher a IsActive, qui doit rester vrai en permanence pour
    // que l'objet continue a suivre le personnage normalement.
    // ApplyStatusEffects est le point d'appel UNIQUE (confirme par IL)
    // par lequel Holdable.Update() declenche ses effets OnActive
    // (ActionType.OnActive = 8) a chaque image -- un Prefix qui retourne
    // false l'annule pour cet appel precis sans affecter Update()
    // lui-meme ni les autres composants/objets.
    [HarmonyPatch(typeof(ItemComponent), nameof(ItemComponent.ApplyStatusEffects))]
    static class Patch_FlashlightSuppressDrainWhenOff
    {
        static bool Prefix(ItemComponent __instance, ActionType type)
        {
            if (type != ActionType.OnActive) { return true; }
            if (!(__instance is Holdable)) { return true; }

            Item item = __instance.Item;
            if (item == null) { return true; }
            if (!ApiHelpers.TryGetManagedItem(item, out var def) || def.SlotType != ApiHelpers.FlashlightSlotType) { return true; }

            return ApiHelpers.ShouldFlashlightBeOn(item);
        }
    }

    // Touche configurable pour allumer/eteindre TOUTES les lampes
    // torches gerees actuellement en jeu pour le personnage a la fois
    // (Parametres -> Mods -> Controles, F par defaut) -- bascule
    // simplement l'interrupteur global ApiHelpers.FlashlightMasterOn,
    // ne fait rien si le personnage n'en porte aucune (rien a basculer).
    //
    // PlayerInput.KeyHit()/ISettingControl.IsHit() sont bien "un seul
    // front montant par pression reelle" du point de vue du JEU, mais
    // CharacterHUD.Draw peut etre appele PLUSIEURS FOIS pour un seul
    // Update() (confirme en jeu : basculer necessitait "plusieurs
    // appuis" pour allumer et "un nombre aleatoire d'appuis" pour
    // eteindre -- signature typique d'un signal KeyHit() qui reste vrai
    // sur plusieurs de ces appels Draw() du meme tick, faisant basculer
    // l'etat plusieurs fois pour un seul appui physique, ce qui
    // s'annule par paires -- Patch_AutoReloadKey ne montrait pas ce
    // symptome car recharger deux fois de suite ne fait rien de mal,
    // contrairement a un vrai bascule on/off). Fix : notre PROPRE
    // detection de front, basee sur IsDown() (etat, pas evenement) et
    // memorisee d'un appel Draw() a l'autre -- ainsi meme si Draw() est
    // rappele plusieurs fois pendant que la touche reste physiquement
    // enfoncee, seul le tout premier de ces appels voit la transition
    // false->true et declenche la bascule.
    [HarmonyPatch(typeof(CharacterHUD), nameof(CharacterHUD.Draw))]
    static class Patch_FlashlightToggleKey
    {
        private static bool wasKeyDown;

        static void Postfix(Character character)
        {
            if (character == null || character != Character.Controlled || character.Inventory == null) { return; }
            if (GUI.KeyboardDispatcher.Subscriber != null) { wasKeyDown = false; return; }

            bool isKeyDown = ApiHelpers.FlashlightToggleKeySetting != null
                ? ApiHelpers.FlashlightToggleKeySetting.IsDown()
                : PlayerInput.KeyDown(Keys.F);
            bool pressed = isKeyDown && !wasKeyDown;
            wasKeyDown = isKeyDown;
            if (!pressed) { return; }

            if (!ApiHelpers.GetAllFlashlightsInPlay(character).Any()) { return; }

            ApiHelpers.FlashlightMasterOn = !ApiHelpers.FlashlightMasterOn;
        }
    }

    // ============================================================
    // Injection des 5 emplacements custom d'API dans Human.xml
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
                LuaCsLogger.Log("[API] Inventaire de l'espece \"" + species + "\" modifie par un autre mod ("
                    + slots.Length + " emplacements au lieu de " + VanillaHumanSlotCount + ") : base vanilla remise dans l'ordre attendu, "
                    + otherModSlots.Count + " emplacement(s) de l'autre mod conserve(s) apres ceux d'API"
                    + (missing > 0 ? ", " + missing + " emplacement(s) vanilla absent(s) recree(s)." : "."));
            }
        }
    }
}

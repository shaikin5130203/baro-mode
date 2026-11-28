# Advanced Personnal Inventory 2.1.0

The biggest update since 2.0.0. It fixes almost every report from the Workshop comments and discussions since 2.0.2, adds support for many more mods, and changes a few things you will notice right away. In multiplayer, the server and every player need the update.

# Item Loss and Crashes

- **Items destroyed when picking them up.** With body armor on and your hotbar and both hands full, clicking a second armor on the floor made it vanish for good. The item now goes to your inventory, or stays visible on the floor. A safety net also puts back on the floor any picked-up item that ended up in no inventory at all, whatever the cause.
- **Server crash when reloading a weapon taken from your back** (multiplayer, very common with Enhanced Armaments, also possible with vanilla rifles and shotguns). Fixed. Bonus: weapons carried on the back are now visible on other players and on bots.
- **Double-clicking with full hands** could throw the item on the floor. It now stays where it was.
- **Contents jumping to another container.** Removing and putting back a worn container (backpack, bandolier, toolbelt...) could send the contents of the *other* containers somewhere else, as if Sort had been clicked. Every item now follows its own container.
- **Medical bag contents scattered** when equipped, with an ammo box always pushed out. Each item now takes the matching slot of its own container, in the same order. When you take the bag off, each item goes back to its original slot. If there is no room, items stay in the bag: they never go to another container, your hands or your hotbar.
- **Infinite storage.** Backpacks, toolbelts, diving suits and heavy weapons (HMG...) are no longer accepted in the generic storage slots. They still fit in their own dedicated slots. Rifles and shotguns are still accepted. Items already stored there in older saves are kept.
- **Special Operations Backpack slots disappearing** (T.S.M): added a protection against one possible cause.

# Bots

- **Bots undressing themselves** (armor, harness, vest items dropped on the floor). Several causes were found and fixed. With Smarter Bot AI, its "re-equip armor" routine made API 2.0.2 drop the item. The workaround (turning `reEquipArmor` off) is no longer needed.
- Bot equipment in the new slots is now properly worn from the start of each round. It is visible without opening their window, and their vest armor actually protects them.
- A bot no longer loses its back weapon after a fight, and no longer takes off its vest when putting on a diving suit.
- Smarter Bot AI no longer moves bot glasses from the Glasses slot to the head slot.
- **Items in personal storage no longer count as worn.** Before, handcuffs in storage locked your hands, a diving suit in a bot's storage could be thrown away, and a radio in storage kept transmitting. Double-clicking an item in storage now takes it in hand, like on the hotbar.

# Multiplayer

- **Gear on other players.** Glasses, toolbelt, vest and back weapons of other players and bots are now drawn on your screen. Armor in the Vest slot now protects in multiplayer too. This was most likely behind "only the host can wear glasses".
- **Treating a conscious player.** The game hides a conscious player's inventory, and that used to hide *your* inventory panel too. Your panel now stays, so you can drag your medical items onto their body. A short notice explains why their inventory is not shown.

# Inventory Panel and Interface

- **Sort now works container by container.** Each container is sorted and stacked on its own, and nothing moves to another container anymore.
- **The equipment row no longer covers hotbar keys 9 and 0.** At high HUD or inventory scale, the 5 extra slots move to a second row above your personal slots.
- **Stacks, bars and sounds.** Orange slots show the full stack count (8 bandages show "x8"). Condition and ammo bars are drawn inside the panel slots. Item move sounds play again.
- **Looting a grabbed body** (ally, NPC or dead crewmate): your own panel now shows next to theirs, centered, and you can drag items both ways.
- **Double-click to treat** with a bandage in the health window now works.
- **Toolbelt flickering** in front of or behind the vest and suit when worn with a vest and a backpack: fixed.
- **Submarine editor:** clicking near the top of the entity menu no longer selects the entity behind it.

# Flashlight

- **Flashlights are now ON by default.** The Toggle Flashlight key (F by default, can be changed in the mod settings) still turns the item in the Flashlight slot on or off.
- Flashlights held by bots and other players are no longer forced off on your screen.

# Worn Items That Need Their Contents

Some worn items only work with something inside them: a helmet battery, a suit seal, armor plates, an oxygen tank. API empties worn containers into your personal storage, so those items stopped working. Detection is now much wider. It covers the NT Thermal H.S.H heated helmet (battery), Immersive Diving Gear helmets (seal and battery) and the T.S.M plate carrier (plates and protection). It also covers lamp, radio and air-recycler backpacks, and fuel tools. Their own slots are now shown in the panel in orange and keep working.

**Two new settings** (Settings > Mods > API):

- **Never lock these items:** item identifiers or tags, separated by commas. Those items keep their own slots working.
- **Always lock these items:** use it only if API wrongly thinks an item needs its contents.

Both settings apply right away, even mid-round. In multiplayer, the server's values are used. When API locks an item, the console shows its identifier once, ready to copy.

**Auto-injector suits** (vanilla PUCS and its modded variants, BaroDrama Wasp and Moray suits...) no longer get fake slots in the panel. An oxygen tank or syringe put there never reached the suit. Use the suit's own slots, which open when you hover its worn slot.

# Compatibility

**API no longer replaces the human character file.** It used to conflict with mods that edit the human character, such as Enhanced Characters: depending on load order, one mod erased the other. All API slots are now added by code, and API keeps working if another mod changes the number of human inventory slots.

New or extended support. Every identifier was checked in the mods' own files:

- **EK Armory:** 47 two-handed weapons on the back; 4 armors, the fire suit and the bandolier in the Vest slot.
- **Enhanced Armaments + Fuel for the Fire:** shields, welding tools, chemical thrower and extinguisher on the back, armored coat in the Vest slot. The EA bandolier now accepts EA magazines and grenades. EA uniforms no longer risk duplicated contents.
- **T.S.M MISSIONS:** 9 vests, the chest rig, the riot shields, both flashlights in the Flashlight slot.
- **Combat Overhaul Legacy:** 102 two-handed weapons on the back, 16 armors including the DES-5 exoskeleton frame, the Ricochet active protection system, the tactical visor and night vision goggles in the Glasses slot, and the COL flashlight. The bandolier now gets the right number of ammo slots under COL.
- **Deep Sea Warfare:** 81 weapons and the reinforced shield on the back, 2 armors, 3 medical belts.
- **Baroverhaul:** 34 two-handed weapons and tools on the back, 6 armors, the clown visor.
- **Arakneas' Mod:** 249 weapons, tools and shields on the back, 17 armors, the medical belt, 2 glasses, 2 flashlights.
- **NT Eyes:** its glasses, aviators, eyepatch and night vision can be worn with a helmet.
- **NT Thermal:** the H.S.H heated helmet keeps its battery and heats.
- **Backpacks:** tactical body armor in the Vest slot. **Modular Backpack:** its weight penalties are recognized, and backpacks with a lamp, monitor, air recycler or scooter keep their battery or tank.
- **Vanilla:** the advanced syringe gun goes on the back like the syringe gun.
- **ItemOptimizer and similar mods:** items in API's dedicated slots now count as worn for other mods. They are no longer slowed down as "stored" items.

Checked with no change needed: Immersive Diving Gear, Enhanced Characters, Backlit Suit and O2 holders, Diving Suit Light Adjustment.

# Known Limitations

- The flashlight on/off state is not synced in multiplayer.
- A flashlight in the Flashlight slot of a bot or another player does not light up on your screen.
- Combat Overhaul Legacy full-body exoskeletons are not handled yet.
- If all your worn containers add up to more than 150 storage slots, the last container is cut short, and the console says so.
- Not tested yet: BetterHealthUI (Rework) and More hat and helmet slots. Please report any layout issue.

# Thanks

A huge thank you to everyone who took the time to report bugs and request mods: ʚPrincess Łunaɞ (for the detailed reports and screenshots), Lem'Nade, Vortex, Niko is cute!, Manger, filya, George9890, Ikaros_HD, !あなたの死!, 萌萌の小兔子, The Larper, 翡翠花音, ohio, Athena, megabuilder, Marquito, questionable lovelyy, Nylan, Crimsonered, abaddon9182, okto_pie and ChrisCross. Keep the reports coming!

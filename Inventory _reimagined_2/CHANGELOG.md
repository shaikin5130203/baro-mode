# Changelog interne (API)

Suivi de travail entre deux versions publiées du mod. Sert de base pour le
changelog joueur au moment de la publication.

Regle de fonctionnement : une correction n'entre dans "Valide" qu'apres
avoir ete testee en jeu et confirmee. Tant que ce n'est pas confirme, elle
reste dans "En attente de validation". Une fois publiee au joueur, une
entree "Valide" est retiree de ce fichier -- elle ne represente plus du
travail en cours.

## Valide -- lot 2.1.0 (pret a publier, 2026-09-15)

Lot du 2026-09-12 au 2026-09-15. Detail, cause et procedure de test de
chaque point dans le carnet de session PENSE-BETE.md (meme numerotation),
conserve hors du dossier du mod. Changelog joueur : CHANGELOG_PLAYER_EN.md.

Validation : retour d'ensemble positif de l'utilisateur en jeu le
2026-09-15 ("ca a l'air plutot bon"). Confirmes explicitement : 23 et 24
(le mod local se charge, emplacements en place), 33, 34 et 35. Les autres
points n'ont pas ete testes un par un, en particulier le multijoueur (6,
13, 22) et les compatibilites qui demandent un mod precis. A transformer
en note de process une fois publie (regle ci-dessus).

1. Objets detruits au ramassage (Lem'Nade) + filet anti-objet fantome.
2. Diagnostic des bots : RETIRE avant publication (ne corrigeait rien).
4. Lampe torche sans lumiere (萌萌の小兔子) : allumee par defaut, lampes
   des bots et des autres joueurs plus forcees eteintes.
5. Double-clic mains pleines qui jetait l'objet au sol.
6. Soins d'un joueur conscient en multijoueur (Niko is cute!).
7. Double-clic pour soigner qui ne soignait jamais.
8. Pillage d'un corps saisi (Ikaros_HD).
9. Editeur de sous-marin, selection au-dessus du curseur (George9890).
10. Compatibilite EK Armory (Athena, megabuilder, Marquito).
11. Panneau : nombre d'objets, jauges d'usure/munitions, sons (Ikaros_HD).
12. Stockage infini (George9890).
13. Equipement invisible sur les autres personnages, armure sans effet
    en multijoueur (Niko is cute!).
14. Compatibilite Enhanced Armaments et Fuel for the Fire.
15. Rangee d'equipement sur les touches 9 et 0, deuxieme rangee
    (okto_pie, ChrisCross, George9890).
16. Conteneurs fonctionnels et reglages "ne jamais / toujours
    verrouiller" (The Larper, Lem'Nade, 翡翠花音).
17. Compatibilite T.S.M MISSIONS et Combat Overhaul Legacy (ohio).
18. Special Operations Backpack, protection contre l'evacuation sur un
    calcul rate (Ikaros_HD, cause non prouvee).
19. Sac medical, contenu disperse (!あなたの死!).
20. Bots qui se deshabillent (Manger, Niko is cute!, filya) ; cause
    principale chez les joueurs de Smarter Bot AI.
21. Objets du stockage comptes comme portes (menottes, IA, radio).
22. Plantage serveur en rechargeant une arme sortie du dos (Vortex) ;
    armes dans le dos visibles sur les autres joueurs.
23. Human.xml d'API retire (Enhanced Characters et mods du meme genre) ;
    injection des emplacements robuste a un inventaire humain modifie.
24. Hash de filelist.xml retire (la copie locale ne se chargeait plus).
25. Compatibilite NT Eyes (Nylan).
26. NT Thermal (The Larper) : le casque H.S.H garde sa pile ; malus de
    poids de Modular Backpack reconnus.
27. Objets des emplacements dedies vus comme portes par les autres mods
    (ItemOptimizer).
28. Compatibilite, deuxieme passe : Combat Overhaul Legacy, lampes T.S.M,
    gilet de Backpacks, advancedsyringegun vanilla.
29. Combinaisons a auto-injecteur (BaroDrama, PUCS vanilla) :
    emplacements factices retires du panneau (abaddon9182).
30. Compatibilite Deep sea Warfare et Baroverhaul.
31. Compatibilite Arakneas' Mod (Crimsonered). Audites sans modification :
    Immersive Diving Gear, Enhanced Characters, Backlit Suit and O2
    holders, Diving Suit Light Adjustment.
32. Bots : lunettes deplacees vers la tete par Smarter Bot AI.
33. Contenu disperse dans un autre conteneur apres avoir retire puis
    remis un sac. CONFIRME.
34. Bouton Trier conteneur par conteneur. CONFIRME.
35. Ceinture a outils qui change de profondeur. CONFIRME.
36. Preparation de la publication : diagnostic 2 retire, textes traduits
    dans les 13 langues (nouveaux reglages, avis du patient, info-bulle de
    Trier mise a jour), modversion 2.1.0.

## Ouvert -- retours Workshop non resolus par la 2.1.0

Tout ce qui a ete traite par le lot 2.1.0 a ete retire de cette liste
le 2026-09-15. Il ne reste que les points encore ouverts.

### Bugs et support

- INTERFACE / comprehension -- "Je ne sais pas pourquoi je dois ouvrir
  le sac a dos pour y mettre des objets, meme a 100 % de capacite il
  ne s'affiche toujours pas" (翡翠花音, Commentaires, 2026-09-06).
  Soit le joueur n'a pas compris que les emplacements du sac sont dans
  le panneau medical (description du mod), soit un vrai cas ou le
  panneau n'apparait pas. A clarifier avec lui.
- SUPPORT -- "Le mod ne fonctionne pas", sans aucun detail : Fenriru
  Okami (2026-08-31), Gremlin (2026-08-31), Нормально (2026-09-02, en
  chinois). Probablement LuaCs absent ou incomplet ; aucun n'a recu de
  reponse.
- Sac mortuaire de NeuroLite : plantage serveur signale apres le lot du
  2026-08-30 (Ikaros_HD). La refonte 2.0.0 devrait avoir supprime cette
  famille de plantages. JAMAIS REVERIFIE.
- Activer le mod en cours de campagne fait perdre l'equipement deja
  porte : voir "Non corrigeable pour l'instant" plus bas. JAMAIS VERIFIE
  sous la nouvelle architecture.
- Special Operations Backpack (T.S.M) : protection posee en 2.1.0
  (point 18), cause jamais prouvee. A surveiller.

### Demandes de fonctionnalite

- Menu de configuration des emplacements, afficher/masquer l'inventaire
  personnel avec la touche H (翡翠花音 2026-09-06, Lem'Nade 2026-09-11).
  Les reglages "ne jamais / toujours verrouiller" de la 2.1.0 couvrent
  le cas des objets fonctionnels, pas le choix des emplacements.
- Taille des piles : manque de place, mod Lua de taille de pile
  incompatible, demande d'un mod XML ou d'une compatibilite (Vortex,
  2026-09-04).
- Emplacement pantalon (horse, 2026-08-24). Jamais repondu.
- Revenir a l'inventaire classique en option (The Larper, 2026-08-31),
  critiques d'equilibrage d'Aress (2026-08-26 : sac ET ceinture, armure
  ET combinaison). Decision de design.
- Rig Aether compte comme Gilet au lieu de Combinaison (Ikaros_HD,
  2026-08-26). Jamais tranche.
- Exosquelettes integraux de Combat Overhaul Legacy (OuterClothes + Head,
  tag plongee). Decision de design.
- Enhanced Reactors (filya, 2026-08-29) : simple question, a priori hors
  perimetre.

### Risques et limites connus (non corriges)

- BetterHealthUI (Rework) : redimensionne et re-ancre la fenetre
  medicale, conflit de mise en page probable. Jamais teste.
- More hat and helmet slots : emplacement lunettes dans 19 casques,
  double emploi avec notre emplacement Lunettes. Jamais teste.
- Especes non humaines a inventaire humain (S.A.F.S, Barotraumatic,
  quelques PNJ T.S.M, EA, COL, Arakneas, Baroverhaul) : recoivent nos
  emplacements. Sans perte connue.
- Au-dela de 150 emplacements de stockage au total, le dernier conteneur
  equipe est coupe (message dans la console).
- Interrupteur de lampe non synchronise en multijoueur ; lampe de
  l'emplacement Lampe d'un bot ou d'un autre joueur non eclairee sur ton
  ecran.
- Reglages "ne jamais / toujours verrouiller" : synchronisation reseau
  jamais verifiee dans cette version de LuaCs.

## Note de process (2026-09-01) -- modversion 2.0.2, publiee

Lot publie sur le Workshop le 2026-09-01, apres confirmation en jeu de
chaque point par l'utilisateur. Retire de la section "Valide" le
2026-09-13, conformement a la regle de ce fichier (une entree publiee
n'est plus du travail en cours).
- Glisser-deposer + verrouillage de la fenetre medicale (3e tentative,
  reussie) : poignee native GUIDragIndicator et bouton
  Verrouiller/Deverrouiller, deplacement applique directement au
  RectTransform de la fenetre via ScreenSpaceOffset. Cause des deux
  echecs precedents : CharacterHealth.UpdateAlignment ne tourne qu'a
  l'ouverture ou au changement de resolution, jamais par image.
- Sac rempli donne a un bot en solo, contenu paraissant absent (rapport
  Princess Luna). Deux causes : en solo pur l'assembly serveur ne tourne
  pas, donc le client balaie desormais tous les personnages ; et le
  dictionnaire de suivi global comparait chaque objet a l'inventaire du
  personnage en cours de traitement, chaque entree memorise desormais son
  porteur. Client et serveur.

## Note de process (2026-09-01/02) -- modversion 2.0.1, publiee

Lot de correctifs post-lancement de la 2.0.0 (rapports Princess Luna
et Marquito), tous confirmes en jeu puis publies sur le Workshop :
debordement de la reserve d'emplacements (StorageSlotCount 60 -> 150,
source unique + journal de diagnostic), dispersion au rehabillage
(regression du cache par tick du correctif FPS, invalidation ciblee,
client+serveur), popup de sous-inventaire bloque ouvert dans un
emplacement generique (IsReservedCategorySlot generalise en
IsManagedBonusSlot), chevauchement de la barre de raccourcis
(AvoidHotbarOverlap base sur HUDLayoutSettings.InventoryAreaLower).
Incident interne notable, jamais publie : un double tiret ("--") dans
des commentaires XML ajoutes a Human.xml rendait le fichier entier
invalide -- toujours verifier l'absence de "--" dans un commentaire
XML. Le glisser-deposer de la fenetre a connu DEUX tentatives ratees et
entierement retirees avant la version finalement retenue (voir le lot
2.0.2 ci-dessus) : detection manuelle de PlayerInput sur notre panneau,
puis GUIDragHandle vers un accumulateur relu seulement dans
UpdateAlignment (qui ne tourne presque jamais -- la cause, comprise
apres coup, a permis la 3e tentative reussie).

## Historique -- ancien mecanisme (retrait du conteneur), remplace le 2026-08-31

Les sections ci-dessous documentent des correctifs sur l'ANCIEN
mecanisme (retrait du conteneur natif), integralement remplace par le
lot publie le 2026-09-01 (voir "Note de process" en bas). Conservees
pour memoire/historique uniquement -- plus aucune n'est d'actualite, le
probleme qu'elles corrigeaient (desynchronisation d'index reseau suite
au retrait d'un composant) ne peut plus se produire dans la nouvelle
architecture (le conteneur natif n'est plus jamais retire, seulement
verrouille).

<details>
<summary>Detail complet (plantage reseau critique, 5 rounds de correctifs ; compatibilite BaroDrama/Combat Overhaul Legacy ; plantage d'initialisation)</summary>

- Correction d'un plantage d'initialisation du mod (2026-08-31, publie
  dans le lot du 2026-08-31). Le correctif reseau du 2026-08-30 (round 3,
  retrait synchronise a la creation d'objet en cours de partie) ciblait
  la methode `EntitySpawner.ItemSpawnInfo.OnSpawned` via le nom de son
  parametre ("entity"). Une mise a jour du jeu a renomme ce parametre
  ("spawnedItem"), ce qui faisait echouer la pose du correctif avec une
  "IL Compile Error" visible dans la console. Or l'appel `PatchAll` du
  mod n'etait pas protege : cette seule erreur interrompait la pose de
  TOUS les correctifs C# declares apres celui-ci -- une partie du mod
  etait donc silencieusement inactive selon la version du jeu. Corrige
  en deux temps : parametre lie par position (`__0`), et `PatchAll`
  entoure d'un try/catch cote client ET serveur.

- Compatibilite avec les mods "BaroDrama" et "Combat Overhaul Legacy" :
  BaroDrama n'avait besoin d'aucun correctif (deja pris en charge par
  la classification generique existante). Combat Overhaul Legacy
  reecrit le "bandolier" vanilla avec 3 nouveaux sous-compartiments
  invisibles pour le mod -- corrige de facon generale (tout identifiant
  deja repertorie a la main se voit aussi scanner ses sous-compartiments,
  en plus de sa capacite principale).

- CRITIQUE -- plantage reseau garanti pour presque n'importe quel objet
  gere, en multijoueur (meme en hebergeant seul). Cause reelle : le
  protocole reseau du jeu identifie un composant par sa POSITION dans
  la liste des composants de l'objet -- retirer le conteneur natif
  cote client sans le faire aussi cote serveur (ou l'inverse) decale
  tous les indices suivants entre les deux, faisant planter le
  prochain evenement reseau sur cet objet. Cinq rounds de correctifs
  successifs (retrait synchronise cote serveur ; retrait synchronise
  via `Item.OnMapLoaded` pour les objets presents au debut de partie ;
  extension a `EntitySpawner.ItemSpawnInfo.OnSpawned` pour la creation
  en cours de partie, notamment le "Body Bag" de Neurolite qui n'est
  jamais vide a sa creation ; suppression du round 3 cote client
  -- code mort, `EntitySpawner.Update()` ne s'execute jamais cote
  client ; garde-fou try/catch sur l'index de redirection, cause du
  dernier residu -- "entity id 65280" -- rapporte par plusieurs
  joueurs sur les missions non liees a un avant-poste).

</details>

## Non corrigeable pour l'instant (a reconsiderer sous la nouvelle architecture)

- Objets geres perdus au chargement d'une sauvegarde EXISTANTE ou ils
  etaient deja ranges dans leur emplacement vanilla d'origine avant la
  mise a jour du mod (typiquement en activant le mod en cours de
  campagne). Ferme sans correctif le 2026-08-26 sous l'ANCIEN
  mecanisme (cause jamais identifiee malgre une enquete approfondie).
  Possible que la nouvelle architecture (qui ne retire plus jamais le
  conteneur natif, donc rien a "reattacher" au personnage apres un
  rechargement) elimine ce probleme par construction -- PAS ENCORE
  verifie explicitement, a tester si un joueur signale ce cas a nouveau.

## Non retenu (pas un bug de notre cote)

- "Tempest" (arme a deux mains de Tidebreaker Arsenals) refusee dans
  l'emplacement Arme interne de certains sacs T.S.M MISSIONS : cet
  emplacement est reserve par T.S.M lui-meme a ses propres armes, une
  limitation native du sac, pas notre systeme de compatibilite (qui
  fonctionne : l'arme se range correctement dans notre propre
  emplacement Armes dans le dos).

## Note de process (2026-08-26)

Le dossier reellement charge par le jeu (`LocalMods\Advanced Personnal
Inventory\`) etait desynchronise du dossier de travail (`Desktop\API\`)
de plusieurs heures pendant une bonne partie de cette session -- tous
les tests effectues pendant cette periode tournaient encore sur
l'ancien code, ce qui a fait croire a plusieurs echecs de correctifs
qui n'avaient en realite jamais ete testes. Resynchronise le
2026-08-26. A verifier avant de conclure qu'un correctif ne fonctionne
pas si le probleme se reproduit de maniere inattendue.

## Note de process (2026-08-28) a (2026-08-31)

Quatre lots publies entre le 2026-08-26 et le 2026-08-31 sur l'ANCIEN
mecanisme (retrait du conteneur) : compatibilite T.S.M/Artifact
Transport Case/Aether Knight Rig/Special Operations Backpack, mod
Backpacks, races non-humaines, combinaison S.A.F.S, puis les cinq
rounds du correctif de plantage reseau critique et le correctif de
plantage d'initialisation (modversion 1.0.10, dernier lot publie sur
l'ancien mecanisme). Voir la section "Historique" ci-dessus pour le
detail technique -- integralement remplace par le lot ci-dessous.

## Note de process (2026-09-01) -- refonte complete, modversion 2.0.0

Changement d'architecture majeur, publie le 2026-09-01 (voir memoire
projet `project_api_experimental_native_lock_architecture` pour
l'historique technique complet du developpement, mene sous un mod
experimental separe -- "API-Experimental" -- avant cette fusion dans
le mod publie). Le mecanisme de gestion des objets equipes a ete
integralement remplace : le conteneur natif d'un objet n'est plus
jamais retire, seulement VERROUILLE (`ItemContainer.Locked`) pendant
qu'il est porte, son contenu deplace vers l'inventaire personnel puis
restaure au retrait. Elimine STRUCTURELLEMENT toute la classe de
plantages reseau ("Received an update for an entity that doesn't
exist") documentee dans "Historique" ci-dessus.

Contenu du lot (voir "Historique" pour le detail technique de chaque
point, tous CONFIRMES en jeu par l'utilisateur avant publication, y
compris une session en multijoueur reel sur les serveurs du jeu,
au-dela des tests solo effectues pendant le developpement) :
- Nouveau mecanisme central (verrouillage au lieu de retrait),
  generalise a tous les objets geres.
- Inventaire personnel regroupe visuellement par objet source, avec
  correction de trois bugs trouves pendant les tests (empilements,
  dispersion au rehabillage, course entre client et serveur).
- Nouvelle categorie d'emplacements ("orange") pour les objets
  fonctionnels exemptes du verrouillage (combinaison de plongee, sacs
  fonctionnels type Oxy-Gen/Shield/Xeno-Backpack, caisse de transport
  d'artefact) : leurs vrais emplacements natifs sont desormais
  affiches directement dans notre panneau, dans notre style, sans
  jamais toucher a leurs fonctions.
- Audit de compatibilite complet sur tous les mods deja pris en charge
  -- deux corrections trouvees au passage (risque de double-comptage,
  trou de parite serveur sur la redirection "orange").
- Correction definitive du clignotement du bouton Trier (une
  precedente tentative sur l'ancien mecanisme avait ete abandonnee
  faute de cause identifiee).
- Nouvelle fonctionnalite : l'inventaire personnel s'affiche desormais
  aussi en saisissant n'importe quel corps (allie, PNJ, ou monstre),
  pas seulement en ouvrant l'onglet medical d'un allie.

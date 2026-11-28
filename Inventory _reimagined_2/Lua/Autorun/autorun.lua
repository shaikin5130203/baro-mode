-- ============================================================
-- Advanced Personnal Inventory (API) -- Etape 12 : interface medicale + correctif C#
-- ============================================================
-- La fenetre medicale (touche H, 100% vanilla) dessine deja un groupe
-- d'emplacements sur son panneau de GAUCHE pour tout emplacement du
-- personnage de type InvSlotType.HealthInterface -- Human.xml (en
-- surcharge, voir Characters/Human/Human.xml) en definit desormais 5
-- au lieu d'1 seul. Rendu et glisser-depose 100% natifs.
--
-- Le blocage rencontre cette nuit (l'objet revient dans la barre du
-- bas au relachement) venait du fait qu'aucun objet ne declare
-- HealthInterface dans ses emplacements autorises (AllowedSlots) --
-- meme le materiel genetique vanilla ne le fait pas dans son propre
-- XML. Toutes les tentatives de contournement en Lua ont echoue a
-- cause de limitations d'interpretation (impossible de modifier la
-- collection .NET renvoyee). Corrige desormais cote C#
-- (CSharp/Client/ApiMod.cs, mod Harmony en memoire) : chaque objet
-- se voit accorder HealthInterface directement dans sa vraie
-- collection .NET, ce qui laisse le jeu gerer le reste normalement.
--
-- Ce script Lua ne s'occupe donc plus que de l'agrandissement visuel
-- du panneau -- plus besoin d'intercepter le glisser-depose ici.
-- ============================================================

-- Chaine des parents partant d'InventorySlotContainer (le composant qui
-- dessine nos emplacements) :
--   InventorySlotContainer -> left (panneau gauche) -> characterIndicatorArea
--   -> healthWindowVerticalLayout -> healthWindow (le cadre entier de
--   la fenetre medicale, normalement fixe a 35%x60% du canevas).
-- Test de mise a l'echelle (20 emplacements bonus, demande explicite) :
-- on agrandit le cadre entier, pas seulement le panneau interieur.
local function WidenHealthWindowLeftPanel(character)
    local okContainer, container = pcall(function() return character.CharacterHealth.InventorySlotContainer end)
    if not okContainer or container == nil then return end

    local okLeft, left = pcall(function() return container.RectTransform.Parent end)
    if not okLeft or left == nil then return end

    local okArea, area = pcall(function() return left.Parent end)
    if okArea and area ~= nil then
        local okVertical, vertical = pcall(function() return area.Parent end)
        if okVertical and vertical ~= nil then
            local okWindow, window = pcall(function() return vertical.Parent end)
            if okWindow and window ~= nil then
                -- Encore reduite : 0.75 de hauteur debordait legerement
                -- en haut de l'ecran (le ScaleBasis "Smallest" du cadre
                -- vanilla amplifie les proportions sur les ecrans larges).
                pcall(function() window.RelativeSize = Vector2(0.5, 0.68) end)
            end
        end
    end

    -- La grille de stockage vit desormais dans son propre panneau
    -- (Patch_StoragePanel, cote C#) -- plus besoin d'elargir celui-ci.
end

Hook.Add("roundStart", "api_roundstart", function()
    local character = Character.Controlled
    if character ~= nil then
        WidenHealthWindowLeftPanel(character)
    end
end)

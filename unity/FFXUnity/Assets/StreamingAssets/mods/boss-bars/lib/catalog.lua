-- Boss catalog, titles, themes, and pure colour math for the bundled boss-bars mod.
-- Ported from the public-domain (Unlicense OR CC0-1.0) fflocal-boxbars data tables.

local M = {}

local BASE = 0x1000
M.YU_PAGODA_L = BASE + 174
M.YU_PAGODA_R = BASE + 173

-- Joint moves whose damage is split equally across living co-bosses (Delta Attack).
local JOINT_CMDS = {
  [0x4000 + 221] = true,
  [0x4000 + 262] = true,
  [0x6000 + 230] = true,
}

function M.is_joint_cmd(cmd)
  return cmd ~= nil and JOINT_CMDS[cmd] == true
end

function M.is_pagoda(mid)
  return mid == M.YU_PAGODA_L or mid == M.YU_PAGODA_R
end

-- Bosses and helpers: monster_id -> { rank, stages, arena, inside_sin }
-- rank: 1 = main/co-boss, 2 = helper beside main, 3 = Yu Pagoda (after own helpers)
-- stages: known in-battle forms (>1 shows form gems; 0 = single form)
local ROSTER = {
  -- Story & optional bosses (from BossIds + HpBarIds)
  [BASE + 99]  = { rank = 1, stages = 0 }, -- Ultima Weapon
  [BASE + 100] = { rank = 1, stages = 0 }, -- Omega Weapon
  [BASE + 101] = { rank = 1, stages = 0 }, -- Tros
  [BASE + 102] = { rank = 1, stages = 0 }, -- Sinspawn Geneaux
  [BASE + 103] = { rank = 2, stages = 0 }, -- Geneaux's Tentacles
  [BASE + 104] = { rank = 1, stages = 0 }, -- Chocobo Eater
  [BASE + 109] = { rank = 1, stages = 0 }, -- Geosgaeno
  [BASE + 110] = { rank = 1, stages = 0 }, -- Oblitzerator
  [BASE + 111] = { rank = 1, stages = 0 }, -- Extractor
  [BASE + 112] = { rank = 1, stages = 0 }, -- Kimahri
  [BASE + 113] = { rank = 1, stages = 0 }, -- Sin (ferry fin)
  [BASE + 114] = { rank = 1, stages = 0 }, -- Sinspawn Echuilles
  [BASE + 117] = { rank = 1, stages = 0 }, -- Sinspawn Gui
  [BASE + 119] = { rank = 1, stages = 0 }, -- Evrae
  [BASE + 120] = { rank = 1, stages = 0 }, -- Evrae Altana
  [BASE + 121] = { rank = 1, stages = 0 }, -- Spherimorph
  [BASE + 122] = { rank = 1, stages = 0 }, -- Crawler
  [BASE + 123] = { rank = 2, stages = 0 }, -- Negator
  [BASE + 124] = { rank = 1, stages = 0 }, -- Seymour
  [BASE + 125] = { rank = 1, stages = 0 }, -- Anima (Seymour's co-boss, joins on summon)
  [BASE + 126] = { rank = 1, stages = 0 }, -- Seymour Natus
  [BASE + 127] = { rank = 2, stages = 0 }, -- Mortibody
  [BASE + 128] = { rank = 1, stages = 0 }, -- Sanctuary Keeper
  [BASE + 129] = { rank = 1, stages = 0 }, -- Spectral Keeper
  [BASE + 130] = { rank = 1, stages = 3 }, -- Yunalesca (3 forms)
  [BASE + 131] = { rank = 1, stages = 0 }, -- Seymour Omnis
  [BASE + 132] = { rank = 1, stages = 2 }, -- Braska's Final Aeon (2 forms)
  [BASE + 134] = { rank = 1, stages = 0 }, -- Biran Ronso
  [BASE + 135] = { rank = 1, stages = 0 }, -- Yenke Ronso (co-boss)
  [BASE + 136] = { rank = 1, stages = 0 }, -- Sin, Left Fin
  [BASE + 137] = { rank = 1, stages = 0 }, -- Sin, Right Fin
  [BASE + 138] = { rank = 1, stages = 0 }, -- Sin
  [BASE + 139] = { rank = 2, stages = 0 }, -- Sinspawn Genais
  [BASE + 140] = { rank = 1, stages = 0 }, -- Overdrive Sin
  [BASE + 141] = { rank = 2, stages = 0 }, -- Guado Guardian (mcyt06_00)
  [BASE + 142] = { rank = 1, stages = 0 }, -- Seymour Flux
  [BASE + 143] = { rank = 2, stages = 0 }, -- Mortiorchis
  [BASE + 153] = { rank = 1, stages = 0 }, -- Lord Ochu
  [BASE + 158] = { rank = 1, stages = 0 }, -- Klikk
  [BASE + 159] = { rank = 1, stages = 0 }, -- Sinspawn Ammes
  [BASE + 160] = { rank = 2, stages = 0 }, -- Sinspawn Gui Head
  [BASE + 161] = { rank = 2, stages = 0 }, -- Sinspawn Gui Arms
  [BASE + 163] = { rank = 1, stages = 0, inside_sin = true }, -- Valefor (inside Sin)
  [BASE + 164] = { rank = 1, stages = 0, inside_sin = true }, -- Ifrit (inside Sin)
  [BASE + 165] = { rank = 1, stages = 0, inside_sin = true }, -- Ixion (inside Sin)
  [BASE + 166] = { rank = 1, stages = 0, inside_sin = true }, -- Shiva (inside Sin)
  [BASE + 167] = { rank = 1, stages = 0, inside_sin = true }, -- Bahamut (inside Sin)
  [BASE + 168] = { rank = 1, stages = 0, inside_sin = true }, -- Anima (inside Sin)
  [BASE + 169] = { rank = 1, stages = 0, inside_sin = true }, -- Yojimbo (inside Sin)
  [BASE + 170] = { rank = 1, stages = 0 }, -- Tanker
  [BASE + 173] = { rank = 3, stages = 0, inside_sin = true }, -- Yu Pagoda (right)
  [BASE + 174] = { rank = 3, stages = 0, inside_sin = true }, -- Yu Pagoda (left)
  [BASE + 176] = { rank = 1, stages = 0 }, -- Yu Yevon
  [BASE + 178] = { rank = 1, stages = 0, inside_sin = true }, -- Cindy (inside Sin)
  [BASE + 179] = { rank = 1, stages = 0, inside_sin = true }, -- Sandy (inside Sin)
  [BASE + 180] = { rank = 1, stages = 0, inside_sin = true }, -- Mindy (inside Sin)
  [BASE + 212] = { rank = 1, stages = 0 }, -- Wendigo
  [BASE + 229] = { rank = 1, stages = 0 }, -- Defender X
  [BASE + 254] = { rank = 1, stages = 0 }, -- Pterya / Belgemine's Valefor
  [BASE + 265] = { rank = 1, stages = 0 }, -- Belgemine's Anima
  [BASE + 272] = { rank = 2, stages = 0 }, -- Ultima Buster part
  [BASE + 273] = { rank = 2, stages = 0 }, -- Ultima Buster part
  [BASE + 284] = { rank = 1, stages = 0 }, -- Grothia / Belgemine's Ifrit
  [BASE + 285] = { rank = 1, stages = 0 }, -- Belgemine's Ixion
  [BASE + 286] = { rank = 1, stages = 0 }, -- Belgemine's Shiva
  [BASE + 287] = { rank = 1, stages = 0 }, -- Spathi / Belgemine's Bahamut
  [BASE + 288] = { rank = 1, stages = 0 }, -- Yojimbo
  [BASE + 289] = { rank = 1, stages = 0 }, -- Belgemine's Sandy
  [BASE + 290] = { rank = 1, stages = 0 }, -- Belgemine's Cindy
  [BASE + 291] = { rank = 1, stages = 0 }, -- Belgemine's Mindy
  -- Dark Aeons & Penance
  [BASE + 334] = { rank = 1, stages = 0 }, -- Dark Valefor
  [BASE + 335] = { rank = 1, stages = 0 }, -- Dark Ifrit
  [BASE + 336] = { rank = 1, stages = 0 }, -- Dark Ixion
  [BASE + 337] = { rank = 1, stages = 0 }, -- Dark Shiva
  [BASE + 338] = { rank = 1, stages = 0 }, -- Dark Bahamut
  [BASE + 339] = { rank = 1, stages = 0 }, -- Dark Anima
  [BASE + 340] = { rank = 1, stages = 0 }, -- Dark Yojimbo
  [BASE + 341] = { rank = 1, stages = 0 }, -- Dark Cindy
  [BASE + 342] = { rank = 1, stages = 0 }, -- Dark Sandy
  [BASE + 343] = { rank = 1, stages = 0 }, -- Dark Mindy
  [BASE + 344] = { rank = 1, stages = 0 }, -- Penance
  [BASE + 345] = { rank = 2, stages = 0 }, -- Penance Left Arm
  [BASE + 346] = { rank = 2, stages = 0 }, -- Penance Right Arm
}

-- Monster Arena creations (minor bosses, no epithet)
local ARENA_IDS = {
  105, 276, 277, 279, 280, 281, 282, 283,
  292, 293, 294, 295, 296, 297, 298, 299, 300, 301, 302, 303,
  304, 305, 306, 307, 308, 309, 310, 311, 312, 313, 314, 315, 316, 317, 318,
}
for i = 1, #ARENA_IDS do
  ROSTER[BASE + ARENA_IDS[i]] = { rank = 1, stages = 0, arena = true }
end

function M.rank(mid, inside_sin)
  local row = ROSTER[mid]
  if not row then return nil end
  if row.inside_sin and not inside_sin then return nil end
  return row.rank
end

function M.listed(mid, inside_sin)
  return M.rank(mid, inside_sin) ~= nil
end

function M.stages(mid)
  local row = ROSTER[mid]
  return row and row.stages or 0
end

function M.is_arena(mid)
  local row = ROSTER[mid]
  return row and row.arena == true or false
end

local BAR_NAMES = {
  [BASE + 140] = "Overdrive Sin",
  [M.YU_PAGODA_L] = "Yu Pagoda (left)",
  [M.YU_PAGODA_R] = "Yu Pagoda (right)",
}

function M.bar_name(mid, game_name)
  return BAR_NAMES[mid] or game_name or ""
end

-- Epithets per form (1-based index; last entry repeats if form exceeds list).
local TITLES = {
  [BASE + 130] = { "FIRST HIGH SUMMONER", "WARDEN OF THE FINAL SUMMONING", "MOTHER OF THE CALM" },
  [BASE + 132] = { "A FATHER'S LAST PRAYER", "VESSEL OF YU YEVON" },
  [BASE + 136] = { "THE CALAMITY RISES" },
  [BASE + 137] = { "THE CALAMITY TURNS" },
  [BASE + 138] = { "THE ENDLESS CALAMITY" },
  [BASE + 140] = { "THE CALAMITY UNLEASHED" },
  [BASE + 131] = { "MAESTER UNBOUND" },
  [BASE + 176] = { "THE SPIRAL OF DEATH" },
  [BASE + 163] = { "WINGS IN THRALL" },
  [BASE + 164] = { "FLAME IN THRALL" },
  [BASE + 165] = { "THUNDER IN THRALL" },
  [BASE + 166] = { "ICE IN THRALL" },
  [BASE + 167] = { "KING IN THRALL" },
  [BASE + 168] = { "SORROW IN THRALL" },
  [BASE + 169] = { "BLADE IN THRALL" },
  [BASE + 178] = { "THE MAGUS SISTERS" },
  [BASE + 179] = { "THE MAGUS SISTERS" },
  [BASE + 180] = { "THE MAGUS SISTERS" },
  [BASE + 170] = { "WARDEN OF THE HIGHWAY" },
  [BASE + 159] = { "FIRST SPAWN OF SIN" },
  [BASE + 109] = { "DWELLER IN THE DROWNED RUINS" },
  [BASE + 158] = { "BANE OF THE SALVAGE CREW" },
  [BASE + 114] = { "SPAWN OF THE OPEN SEA" },
  [BASE + 101] = { "TERROR OF THE FLOODED HALL" },
  [BASE + 113] = { "THE CALAMITY STIRS" },
  [BASE + 102] = { "SCOURGE OF KILIKA" },
  [BASE + 110] = { "WRECKER OF THE STADIUM" },
  [BASE + 104] = { "BANE OF THE HIGHROAD" },
  [BASE + 117] = { "RUIN OF OPERATION MI'IHEN" },
  [BASE + 111] = { "HUNTER OF THE MOONFLOW" },
  [BASE + 121] = { "THE SHIFTING SPHERE" },
  [BASE + 122] = { "SIEGE MACHINA" },
  [BASE + 124] = { "MAESTER OF THE GUADO" },
  [BASE + 119] = { "GUARDIAN OF THE SKIES" },
  [BASE + 120] = { "THE GUARDIAN UNDYING" },
  [BASE + 126] = { "MAESTER RETURNED" },
  [BASE + 112] = { "THE SILENT GUARDIAN" },
  [BASE + 134] = { "PRIDE OF THE RONSO" },
  [BASE + 135] = { "PRIDE OF THE RONSO" },
  [BASE + 125] = { "BOUND IN SORROW" },
  [BASE + 334] = { "SHADOW OVER BESAID" },
  [BASE + 335] = { "FURY OF THE BURNING SANDS" },
  [BASE + 336] = { "THUNDER STALLION" },
  [BASE + 337] = { "QUEEN OF ENDLESS WINTER" },
  [BASE + 338] = { "DEVOURER OF DREAMS" },
  [BASE + 339] = { "SORROW UNBOUND" },
  [BASE + 340] = { "IF YOU HAVE TO ASK" },
  [BASE + 341] = { "THE DELTA'S ANCHOR" },
  [BASE + 342] = { "THE DELTA'S EDGE" },
  [BASE + 343] = { "THE DELTA'S SPARK" },
  [BASE + 289] = { "BELGEMINE'S LAST CHALLENGE" },
  [BASE + 290] = { "BELGEMINE'S LAST CHALLENGE" },
  [BASE + 291] = { "BELGEMINE'S LAST CHALLENGE" },
  [BASE + 142] = { "MAESTER ASCENDANT" },
  [BASE + 128] = { "KEEPER OF THE SACRED PATH" },
  [BASE + 129] = { "KEEPER OF THE DOME" },
  [BASE + 99]  = { "RELIC OF A LOST AGE" },
  [BASE + 100] = { "THE LAST WEAPON" },
  [BASE + 344] = { "THE FINAL TRIAL" },
  [BASE + 153] = { "ELDER OF THE KILIKA WOODS" },
  [BASE + 212] = { "BRUTE OF THE GUADO GUARD" },
  [BASE + 229] = { "THE CALM LANDS' ROGUE MACHINA" },
  [BASE + 254] = { "WINGS OF A RIVAL SUMMONER" },
  [BASE + 284] = { "FLAME OF A RIVAL SUMMONER" },
  [BASE + 285] = { "THUNDER OF A RIVAL SUMMONER" },
  [BASE + 286] = { "ICE OF A RIVAL SUMMONER" },
  [BASE + 287] = { "MAJESTY OF A RIVAL SUMMONER" },
  [BASE + 288] = { "THE BLADE FOR HIRE" },
  [BASE + 265] = { "SORROW OF A RIVAL SUMMONER" },
}

-- Encounter-specific title overrides (monster_id, battle_scene)
local ENCOUNTER_TITLES = {
  [BASE + 336] = { [0x012F0047] = "LIGHTNING STRIKES TWICE" }, -- Dark Ixion 2nd encounter
}

function M.epithet(mid, stage, stages, scene)
  if M.is_arena(mid) then return nil end
  if scene and ENCOUNTER_TITLES[mid] and ENCOUNTER_TITLES[mid][scene] then
    return ENCOUNTER_TITLES[mid][scene]
  end
  local list = TITLES[mid]
  local t = nil
  if list then
    local idx = math.max(1, math.min(stage or 1, #list))
    t = list[idx]
  end
  if (stages or 0) > 1 and (stage or 1) >= stages then
    return t or "FINAL FORM"
  end
  return t
end

-- Co-boss group classification & titles
local GROUP_MAP = {
  [178] = "magus_sin", [179] = "magus_sin", [180] = "magus_sin",
  [134] = "ronso", [135] = "ronso",
  [124] = "seymour", [125] = "seymour",
  [341] = "dark", [342] = "dark", [343] = "dark",
  [289] = "remiem", [290] = "remiem", [291] = "remiem",
}

function M.group_of(mid)
  if not mid then return nil end
  return GROUP_MAP[mid - BASE]
end

function M.group_titles(bosses)
  if not bosses or #bosses < 2 then return nil end
  local g = M.group_of(bosses[1].monster_id)
  if not g then return nil end
  for i = 2, #bosses do
    if M.group_of(bosses[i].monster_id) ~= g then return nil end
  end
  if g == "magus_sin" then
    return { title = "THE MAGUS SISTERS", subtitle = "FINAL AEONS", epithet = "THE MAGUS SISTERS", group = g }
  elseif g == "ronso" then
    return { title = "BIRAN & YENKE", subtitle = "PRIDE OF THE RONSO", epithet = "PRIDE OF THE RONSO", group = g }
  elseif g == "seymour" then
    return { title = "SEYMOUR & ANIMA", subtitle = "BOUND IN SORROW", epithet = "MAESTER OF THE GUADO", group = g }
  elseif g == "remiem" then
    return { title = "MAGUS SISTERS", subtitle = "BELGEMINE'S LAST CHALLENGE", epithet = "BELGEMINE'S LAST CHALLENGE", group = g }
  elseif g == "dark" then
    if #bosses >= 3 then
      return { title = "DARK MAGUS SISTERS", subtitle = "THE DARK TRINITY ASCENDS", epithet = "DARK MAGUS SISTERS", group = g }
    else
      local t = string.upper(bosses[1].name or "") .. " & " .. string.upper(bosses[2].name or "")
      return { title = t, subtitle = "THE DARK TRINITY ASCENDS", epithet = "DARK MAGUS SISTERS", group = g }
    end
  end
  return nil
end

function M.lead_epithet(boss, gtitles)
  if gtitles and gtitles.group ~= "seymour" and gtitles.epithet then
    return gtitles.epithet
  end
  return M.epithet(boss.monster_id, boss.stage, boss.stages, boss.scene)
end

-- Palettes { top, mid, bottom } (0xRRGGBB)
local JADE  = { 0x9AF5C8, 0x3CC489, 0x1F8A5B }
local VIOLET = { 0xD9B8FF, 0x9B5CF0, 0x4A1F9A }
local BLOOD = { 0xFF8FA0, 0xD81E3C, 0x6A0618 }
M.JADE = JADE
M.BLOOD = BLOOD

local PAL = {
  ORCHID =             { 0xE2B4FF, 0xA85CEC, 0x4E1C86 },
  DEEP_VIOLET =        { 0xB4A0FF, 0x6236E8, 0x220E80 },
  SAPPHIRE =           { 0xB0D8FF, 0x3C8CF0, 0x123E8A },
  ABYSS =              { 0x96F2E6, 0x1FB2A4, 0x0A5652 },
  ABYSS_HOT =          { 0xB4FFEE, 0x10D8B4, 0x005E4C },
  AZURE =              { 0xCDEFFF, 0x4FB4F0, 0x175A90 },
  PYREFLY =            { 0xCED8FF, 0x7C8AF2, 0x2C3488 },
  ROSE =               { 0xFFB6E2, 0xDE56B2, 0x781A5C },
  NIGHT =              { 0xE6A0FF, 0xB02CE0, 0x480A6E },
  INDIGO_TIDE =        { 0xBEBAEE, 0x7971D0, 0x363176 },
  MOSS =               { 0xB1D7AE, 0x5B9C4D, 0x234E0C },
  SLATE_HIDE =         { 0xB3CEEA, 0x588EC0, 0x184567 },
  VERDIGRIS =          { 0xABDACC, 0x3EA085, 0x00503C },
  MACHINA_TEAL =       { 0xA7D7E2, 0x2A9CAE, 0x004D55 },
  SONAR_CYAN =         { 0xB9EAFE, 0x3DADCF, 0x005669 },
  RONSO_BLUE =         { 0xB9CFF4, 0x618DCE, 0x204471 },
  JELLY_LILAC =        { 0xE1C1E7, 0xAA74BB, 0x563266 },
  CARAPACE_MAUVE =     { 0xD0AFC9, 0x9C6496, 0x502A4F },
  DREAM_BLUE =         { 0xA2BDE3, 0x467CC0, 0x093B6A },
  SPAWN_WINE =         { 0xD2A5BF, 0xA2568A, 0x542048 },
  WYRM_VIOLET =        { 0xD1BCF2, 0x956ED2, 0x482E77 },
  GRAVE_TEAL =         { 0xABD9CF, 0x3E9F8C, 0x005041 },
  GLACIER =            { 0xBBE9FF, 0x42ACD2, 0x00566C },
  MACHINA_SLATE =      { 0xB9C7E9, 0x6985C0, 0x293F68 },
  CERULEAN =           { 0xAAD6E7, 0x349AB6, 0x004C5B },
  CHAINED_WINE =       { 0xD8A2BD, 0xAB4E88, 0x5A1847 },
  LAVENDER =           { 0xCCCCF9, 0x8485D6, 0x3B3E77 },
  KEEPER_STEEL =       { 0xC4C3E5, 0x7E7FBB, 0x393B66 },
  KEEPER_INDIGO =      { 0xABAFE5, 0x6267CA, 0x282C73 },
  MANE_OLIVE =         { 0xCDDFB5, 0x87A14D, 0x414F07 },
  RONSO_TEAL =         { 0xA7D8DF, 0x289DA9, 0x004D52 },
  FLUX_VIOLET =        { 0xC2A2DC, 0x8B50BE, 0x451A6D },
  BLOOM_MAGENTA =      { 0xE1AED5, 0xB25AA7, 0x5D1F5B },
  HIGHWAY_STEEL =      { 0xA7CEE2, 0x3D91B3, 0x00475C },
  FROST_HIDE =         { 0xB5D1ED, 0x5792C2, 0x164868 },
  SAGE_STONE =         { 0xB9DECF, 0x5CA385, 0x1E523B },
  CORE_CYAN =          { 0xC0F6FF, 0x2CC3D2, 0x006167 },
  OMEGA_IRIS =         { 0xB5ADD9, 0x7466B5, 0x352C65 },
  IRON_IRIS =          { 0xC0CCF7, 0x7087D5, 0x2C4076 },
  MANTIS_TEAL =        { 0xAFE6EB, 0x20ACB3, 0x005557 },
  WING_VIOLET =        { 0xD5BBEC, 0x9B6DC8, 0x4D2D70 },
  HELLFIRE =           { 0xEFB2D4, 0xC459A1, 0x681C56 },
  SPARK_LILAC =        { 0xDFDDFF, 0x9693E6, 0x454580 },
  GLACIER_PERIWINKLE = { 0xD5E0FF, 0x7E9CE3, 0x334B7D },
  SKYDRAGON_BLUE =     { 0xA2BCE7, 0x467AC6, 0x09396E },
  ROBE_PLUM =          { 0xD0ADD1, 0x9B60A4, 0x4F2659 },
  BLIGHT_GREEN =       { 0xA7CCAF, 0x4E925A, 0x19491E },
  CINDER_PLUM =        { 0xC29EBB, 0x8F538A, 0x492049 },
  STORM_VIOLET =       { 0xBDB3E2, 0x7D6AC0, 0x3A2E6C },
  BLACK_ICE =          { 0xADDFE4, 0x30A4AC, 0x005154 },
  VOID_SAPPHIRE =      { 0x85A4CC, 0x1E65AA, 0x002F55 },
  GRAVE_MOSS =         { 0xB6C8A7, 0x708B4B, 0x344411 },
  MIDNIGHT_PLUM =      { 0xAC97C0, 0x734F99, 0x371E55 },
  DEEP_IRIS =          { 0xB7ABE2, 0x7860C4, 0x372770 },
  DEEP_MANTIS =        { 0x9BC3C9, 0x328891, 0x004347 },
  DUSK_ROSE =          { 0xE2A6C7, 0xB74D94, 0x61144F },
  PENANCE_MULBERRY =   { 0xD3A3C5, 0xA45196, 0x551B51 },
  SHELL_LILAC =        { 0xDBC5E4, 0xA07BB6, 0x503762 },
  ECLIPSE_INDIGO =     { 0xA5ADDF, 0x5B67C2, 0x232D6E },
  DUSK_MAUVE =         { 0xD7B6CA, 0xA36B93, 0x542E4C },
  OLIVE_PLATE =        { 0xCAD7B2, 0x87984F, 0x424A0F },
  PLUM_STEEL =         { 0xBFB4D8, 0x806DAF, 0x3C3060 },
  ARCANE_ORB =         { 0xE2BEF3, 0xAC6CD1, 0x572B76 },
  STAR_STEEL =         { 0xC1D6F3, 0x6B95C8, 0x27496C },
  VENOM_LIME =         { 0xD6EFBC, 0x8CB147, 0x445700 },
  CRYSTAL_BLUE =       { 0xC1DFF8, 0x62A0CA, 0x1C4F6C },
  FUCHSIA =            { 0xF6AED1, 0xCE4F9D, 0x6F1054 },
  WOLF_WINE =          { 0xD8A7BB, 0xAB5781, 0x5A1F42 },
  FLAN_INDIGO =        { 0xB3B7E3, 0x6A72C0, 0x2C346B },
  SPOT_AZURE =         { 0xACD4F0, 0x3D96C6, 0x004A67 },
  PLUME_SKY =          { 0xC3E8FC, 0x5DAACB, 0x13556B },
  STING_LIME =         { 0xD8F3BC, 0x8DB541, 0x455900 },
  EYE_CYAN =           { 0xB5E4F1, 0x3EA8BE, 0x005460 },
  NIGHT_PLUME =        { 0xC2A7DB, 0x8959BA, 0x432169 },
  SHEEN_TEAL =         { 0xA7D1CE, 0x3E9790, 0x004B45 },
  BRUTE_BLUE =         { 0xA8C2EE, 0x4C80CD, 0x0E3D72 },
  DRAKE_ROSE =         { 0xF4BBD3, 0xC8659B, 0x6B2551 },
  MIASMA_GREEN =       { 0xA3CCB7, 0x42926B, 0x0A492B },
  AMETHYST =           { 0xCAAEDA, 0x9262B3, 0x482863 },
  VOID_MAGENTA =       { 0xD5B2DF, 0xA063B8, 0x512766 },
  MAUVE_HIDE =         { 0xDBB3CD, 0xAA6598, 0x582950 },
  HEX_VIOLET =         { 0xBEA9DE, 0x835CBE, 0x3F246C },
  WHISKER_AQUA =       { 0xB3E6E6, 0x39ABAA, 0x005553 },
  IRON_NAVY =          { 0xA7B3DA, 0x5971B5, 0x203464 },
  SERPENT_JADE =       { 0x9FC6AE, 0x438C60, 0x0F4624 },
  ABADDON_BLUE =       { 0x9DB2D6, 0x4772B1, 0x103561 },
  FUSE_MAGENTA =       { 0xF4B8E3, 0xC75EB6, 0x691F64 },
  CACTUS_GREEN =       { 0xCCF6C1, 0x74BA4E, 0x335D00 },
  BARROW_TEAL =        { 0xA2CBC5, 0x3B9184, 0x00483E },
  SPROUT_MINT =        { 0xC0EDDB, 0x5AB290, 0x165A40 },
  TONBERRY_GREEN =     { 0xB0DBB6, 0x52A15A, 0x1A5119 },
  BLADE_VIOLET =       { 0xBBB5D9, 0x7A6FB1, 0x383261 },
}

local DEFAULT_FORMS = { JADE, VIOLET }
local FORMS = {
  [101] = { PAL.INDIGO_TIDE }, [102] = { PAL.MOSS }, [104] = { PAL.SLATE_HIDE }, [109] = { PAL.VERDIGRIS },
  [110] = { PAL.MACHINA_TEAL }, [111] = { PAL.SONAR_CYAN }, [112] = { PAL.RONSO_BLUE }, [113] = { PAL.ABYSS },
  [114] = { PAL.JELLY_LILAC }, [158] = { PAL.CARAPACE_MAUVE }, [159] = { PAL.DREAM_BLUE }, [117] = { PAL.SPAWN_WINE },
  [119] = { PAL.WYRM_VIOLET }, [120] = { PAL.GRAVE_TEAL }, [121] = { PAL.GLACIER }, [122] = { PAL.MACHINA_SLATE },
  [124] = { PAL.CERULEAN }, [125] = { PAL.CHAINED_WINE }, [126] = { PAL.LAVENDER }, [128] = { PAL.KEEPER_STEEL },
  [129] = { PAL.KEEPER_INDIGO }, [134] = { PAL.MANE_OLIVE }, [135] = { PAL.RONSO_TEAL }, [142] = { PAL.FLUX_VIOLET },
  [153] = { PAL.BLOOM_MAGENTA }, [170] = { PAL.HIGHWAY_STEEL }, [212] = { PAL.FROST_HIDE }, [229] = { PAL.SAGE_STONE },
  [99]  = { PAL.CORE_CYAN }, [100] = { PAL.OMEGA_IRIS },
  [130] = { PAL.ORCHID, PAL.DEEP_VIOLET }, [131] = { PAL.AZURE }, [132] = { PAL.SAPPHIRE },
  [136] = { PAL.ABYSS }, [137] = { PAL.ABYSS }, [138] = { PAL.ABYSS }, [140] = { PAL.ABYSS_HOT },
  [163] = { PAL.PYREFLY }, [164] = { PAL.PYREFLY }, [165] = { PAL.PYREFLY }, [166] = { PAL.PYREFLY },
  [167] = { PAL.PYREFLY }, [168] = { PAL.PYREFLY }, [169] = { PAL.PYREFLY }, [176] = { PAL.NIGHT },
  [178] = { PAL.IRON_IRIS }, [179] = { PAL.MANTIS_TEAL }, [180] = { PAL.ROSE },
  [254] = { PAL.WING_VIOLET }, [265] = { PAL.CHAINED_WINE }, [284] = { PAL.HELLFIRE }, [285] = { PAL.SPARK_LILAC },
  [286] = { PAL.GLACIER_PERIWINKLE }, [287] = { PAL.SKYDRAGON_BLUE }, [288] = { PAL.ROBE_PLUM },
  [289] = { PAL.MANTIS_TEAL }, [290] = { PAL.IRON_IRIS }, [291] = { PAL.ROSE },
  [334] = { PAL.BLIGHT_GREEN }, [335] = { PAL.CINDER_PLUM }, [336] = { PAL.STORM_VIOLET }, [337] = { PAL.BLACK_ICE },
  [338] = { PAL.VOID_SAPPHIRE }, [339] = { PAL.GRAVE_MOSS }, [340] = { PAL.MIDNIGHT_PLUM },
  [341] = { PAL.DEEP_IRIS }, [342] = { PAL.DEEP_MANTIS }, [343] = { PAL.DUSK_ROSE }, [344] = { PAL.PENANCE_MULBERRY },
  [105] = { PAL.SHELL_LILAC }, [276] = { PAL.ECLIPSE_INDIGO }, [277] = { PAL.DUSK_MAUVE }, [279] = { PAL.OLIVE_PLATE },
  [280] = { PAL.PLUM_STEEL }, [281] = { PAL.ARCANE_ORB }, [282] = { PAL.STAR_STEEL }, [283] = { PAL.VENOM_LIME },
  [292] = { PAL.CRYSTAL_BLUE }, [293] = { PAL.FUCHSIA }, [294] = { PAL.WOLF_WINE }, [295] = { PAL.FLAN_INDIGO },
  [296] = { PAL.SPOT_AZURE }, [297] = { PAL.PLUME_SKY }, [298] = { PAL.STING_LIME }, [299] = { PAL.EYE_CYAN },
  [300] = { PAL.NIGHT_PLUME }, [301] = { PAL.SHEEN_TEAL }, [302] = { PAL.BRUTE_BLUE }, [303] = { PAL.DRAKE_ROSE },
  [304] = { PAL.MIASMA_GREEN }, [305] = { PAL.AMETHYST }, [306] = { PAL.VOID_MAGENTA }, [307] = { PAL.MAUVE_HIDE },
  [308] = { PAL.HEX_VIOLET }, [309] = { PAL.WHISKER_AQUA }, [310] = { PAL.IRON_NAVY }, [311] = { PAL.SERPENT_JADE },
  [312] = { PAL.ABADDON_BLUE }, [313] = { PAL.FUSE_MAGENTA }, [314] = { PAL.CACTUS_GREEN }, [315] = { PAL.BARROW_TEAL },
  [316] = { PAL.SPROUT_MINT }, [317] = { PAL.TONBERRY_GREEN }, [318] = { PAL.BLADE_VIOLET },
}

local WARM_WOUNDED  = { 0xFFD27A, 0xF0A21E, 0xA25E06 }
local WARM_LOW      = { 0xFFA070, 0xEC5A1C, 0x8E2A06 }
local WARM_CRITICAL = { 0xFFB4A8, 0xFF2A22, 0x8A0A08 }
local FINAL_WOUNDED = { 0xE8788C, 0xB01634, 0x520412 }
local FINAL_LOW     = { 0xC85E74, 0x880E28, 0x3A020C }
local FINAL_CRIT    = { 0x9A4056, 0x600A1E, 0x240206 }

function M.tier(hp, max_hp)
  if hp <= 0 then return "dead" end
  if max_hp <= 0 then return "normal" end
  local pct = (hp * 100) / max_hp
  if pct <= 10 then return "critical" end
  if pct <= 25 then return "low" end
  if pct < 50 then return "wounded" end
  return "normal"
end

function M.form_fill(stage, stages, mid)
  if (stages or 0) > 1 and (stage or 1) >= stages then
    return BLOOD
  end
  local num = mid and (mid >= BASE and (mid - BASE) or mid) or 0
  local list = FORMS[num] or DEFAULT_FORMS
  local idx = math.max(1, math.min(stage or 1, #list))
  return list[idx]
end

function M.tier_fill(tier, stage, stages, mid)
  local final = (stages or 0) > 1 and (stage or 1) >= stages
  if final then
    if tier == "normal" then return BLOOD end
    if tier == "wounded" then return FINAL_WOUNDED end
    if tier == "low" then return FINAL_LOW end
    if tier == "critical" then return FINAL_CRIT end
    return WARM_CRITICAL
  end
  if tier == "normal" then
    return M.form_fill(stage, stages, mid)
  elseif tier == "wounded" then
    return WARM_WOUNDED
  elseif tier == "low" then
    return WARM_LOW
  end
  return WARM_CRITICAL
end

function M.helper_fill(tier)
  if tier == "wounded" then return WARM_WOUNDED end
  if tier == "low" then return WARM_LOW end
  if tier == "critical" or tier == "dead" then return WARM_CRITICAL end
  return JADE
end

local function luma(c)
  local r = math.floor(c / 65536) % 256
  local g = math.floor(c / 256) % 256
  local b = c % 256
  return 0.2126 * r + 0.7152 * g + 0.0722 * b
end

local function mix_rgb(a, b, t)
  local ar = math.floor(a / 65536) % 256
  local ag = math.floor(a / 256) % 256
  local ab = a % 256
  local br = math.floor(b / 65536) % 256
  local bg = math.floor(b / 256) % 256
  local bb = b % 256
  local r = math.max(0, math.min(255, math.floor(ar + (br - ar) * t + 0.5)))
  local g = math.max(0, math.min(255, math.floor(ag + (bg - ag) * t + 0.5)))
  local bl = math.max(0, math.min(255, math.floor(ab + (bb - ab) * t + 0.5)))
  return r * 65536 + g * 256 + bl
end

local function lift_rgb(c, min_l)
  local l = luma(c)
  if l >= min_l then return c end
  local t = (min_l - l) / (255 - l)
  local res = mix_rgb(c, 0xFFFFFF, t)
  if luma(res) < min_l then res = mix_rgb(c, 0xFFFFFF, math.min(1, t + 0.01)) end
  return res
end

function M.gem_colors(stage, stages, mid)
  local f = M.form_fill(stage, stages, mid)
  local m = lift_rgb(f[2], 105)
  return {
    light = lift_rgb(f[1], 170),
    mid = m,
    dark = lift_rgb(f[3], 52),
    rim = mix_rgb(0x9AA0C4, m, 0.55),
  }
end

function M.gems_for_boss(stages, mid)
  if (stages or 0) <= 1 then return {} end
  local out = {}
  for i = 1, stages do
    out[i] = M.gem_colors(i, stages, mid)
  end
  return out
end

function M.name_color(mid, stage, stages)
  local f = M.form_fill(stage, stages, mid)
  return mix_rgb(0xE6E9F6, f[1], 0.16)
end

-- Exact 4-stop vertical boss name gradient (HpHerald.name_tint: silver top -> theme-tinted bottom).
function M.name_gradient(mid, stage, stages)
  local f = M.form_fill(stage, stages, mid)
  return {
    top = 0xFFFFFF,
    mid = 0xE6E9F6,
    low = mix_rgb(0xC8CDE6, f[1], 0.22),
    bot = mix_rgb(0xAEB5D6, f[2], 0.42),
  }
end

return M

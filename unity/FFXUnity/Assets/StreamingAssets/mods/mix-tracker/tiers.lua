-- Mix Tracker tier table (FFXU's own judgement, pure numeric command IDs — zero game text).
-- Edit ONLY this table to adjust which Mix results belong to S, A, B, C, D, or E tier.
-- Command IDs are the 64 Mix Overdrive commands in battle/kernel/command.bin (0x308b..0x30ca).
-- See README.md for the tiering criteria.

local M = {}

M.ORDER = { "S", "A", "B", "C", "D", "E" }

M.RANK = {
  S = 1,
  A = 2,
  B = 3,
  C = 4,
  D = 5,
  E = 6,
}

-- Distinct, accessible badge colours matched to FFXU's dark teal UI palette.
M.COLORS = {
  S = "#f5c86b", -- Radiant gold
  A = "#f28466", -- Warm coral
  B = "#7ad6c4", -- Bright teal
  C = "#7eb4e8", -- Sky blue
  D = "#b4a7d6", -- Soft lavender
  E = "#96a3a6", -- Muted slate
}

M.TEXT_COLORS = {
  S = "#0b161b",
  A = "#0b161b",
  B = "#0b161b",
  C = "#0b161b",
  D = "#0b161b",
  E = "#0b161b",
}

-- Result command ID (0x308b..0x30ca) -> tier letter ("S".."E").
-- Pure numeric table: names are always read from the game's localized kernel text at run time.
M.BY_RESULT = {
  -- Non-elemental damage (6 commands: power 7..180)
  [0x308b] = "E", -- power 7
  [0x308c] = "D", -- power 16
  [0x308d] = "C", -- power 27
  [0x308e] = "B", -- power 54
  [0x308f] = "A", -- power 100
  [0x3090] = "S", -- power 180 (top-power non-elemental multi-hit)

  -- Status + non-elemental damage (4 commands: power 22..146, 6..12 statuses)
  [0x3091] = "D", -- power 22, 6 statuses
  [0x3092] = "C", -- power 45, 7 statuses
  [0x3093] = "B", -- power 72, 11 statuses
  [0x3094] = "S", -- power 146, 12 statuses

  -- Fire multi-hit & status variants (5 commands)
  [0x3095] = "E", -- tier-1 elemental
  [0x3096] = "D", -- tier-2 elemental
  [0x3097] = "C", -- tier-3 elemental
  [0x3098] = "C", -- elemental + 7 statuses
  [0x3099] = "B", -- top elemental + 11 statuses

  -- Lightning multi-hit & status variants (5 commands)
  [0x309a] = "E",
  [0x309b] = "D",
  [0x309c] = "C",
  [0x309d] = "C",
  [0x309e] = "B",

  -- Water multi-hit & status variants (5 commands)
  [0x309f] = "E",
  [0x30a0] = "D",
  [0x30a1] = "C",
  [0x30a2] = "C",
  [0x30a3] = "B",

  -- Ice multi-hit & status variants (5 commands)
  [0x30a4] = "E",
  [0x30a5] = "D",
  [0x30a6] = "C",
  [0x30a7] = "C",
  [0x30a8] = "B",

  -- Fractional / special HP attacks (3 commands)
  [0x30a9] = "C", -- 1/2 HP gravity
  [0x30aa] = "B", -- 3/4 HP gravity
  [0x30ab] = "B", -- special HP reduction

  -- Healing & revival (9 commands)
  [0x30ac] = "D", -- basic party HP heal
  [0x30ad] = "D", -- party status cure
  [0x30ae] = "B", -- party heal + status cure
  [0x30af] = "A", -- party revive + high heal
  [0x30b0] = "B", -- party revive + heal
  [0x30b1] = "C", -- single full HP/MP
  [0x30b2] = "A", -- party full HP/MP
  [0x30b3] = "A", -- party full HP/MP + status cure
  [0x30b4] = "S", -- party full HP/MP + cure + revive

  -- Elemental Nul & stat-stack defensive buffs (4 commands)
  [0x30b5] = "D", -- single Nul-all
  [0x30b6] = "B", -- party Nul-all
  [0x30b7] = "A", -- party Nul-all + 5x offensive/magic stacks
  [0x30b8] = "S", -- party Nul-all + 5x all four stat stacks

  -- Protective barrier & Auto-Life buffs (4 commands)
  [0x30b9] = "B", -- party Protect + Shell
  [0x30ba] = "A", -- party Protect + Shell + Haste
  [0x30bb] = "A", -- party Protect + Shell + Haste + Regen
  [0x30bc] = "S", -- party Protect + Shell + Haste + Regen + Auto-Life

  -- Special max-HP, max-MP, 0-MP, 9999, crit, and Overdrive-rate buffs (14 commands)
  [0x30bd] = "C", -- single 2x max HP
  [0x30be] = "A", -- party 2x max HP
  [0x30bf] = "S", -- party 2x max HP + 5x physical stacks
  [0x30c0] = "D", -- single 2x max MP
  [0x30c1] = "B", -- party 2x max MP
  [0x30c2] = "A", -- party 2x max MP + 5x magic stacks
  [0x30c3] = "C", -- single 0 MP cost
  [0x30c4] = "S", -- party 0 MP cost
  [0x30c5] = "A", -- single 9999 effect
  [0x30c6] = "S", -- party 9999 effect
  [0x30c7] = "C", -- single always critical
  [0x30c8] = "A", -- party always critical
  [0x30c9] = "B", -- party 1.5x Overdrive fill
  [0x30ca] = "A", -- party 2x Overdrive fill
}

function M.of(result_id)
  return M.BY_RESULT[result_id] or "C"
end

function M.rank(tier)
  return M.RANK[tier] or 3
end

function M.color(tier)
  return M.COLORS[tier] or M.COLORS.C
end

function M.text_color(tier)
  return M.TEXT_COLORS[tier] or "#0b161b"
end

return M

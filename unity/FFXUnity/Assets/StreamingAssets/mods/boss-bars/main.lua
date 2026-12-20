-- Bundled mod: Boss bars (Herald boss bar, phases, Overdrive gauge, multi-boss
-- Lead + row / Peers, helper plates, anchored fiend plates, damage/kill/overkill
-- floats, and Settings › Mods controls).
-- Event-driven via API 14 retained ffxu.draw elements (zero per-frame Lua work).

local cat = require("lib.catalog")
local model = require("lib.model")

local st = model.new()

-- Constants matching HpHerald / HpMultiLayout / HpOdLayout / BarRenderer.HpBars design units (1080p)
local GOLD_EPITHET    = 0xD8C28C
local GOLD_RULE       = 0xF3B53A
local STEEL_RIM       = 0x8E93B4
local CRIMSON_EPITHET = 0xFF9C86
local CRIMSON_RULE    = 0xE0304E
local CRIMSON_RIM     = 0x7A1A26
local INK_TEXT        = 0xF4F5F9
local MUTE_TEXT       = 0xBCC0D8
local DEAD_TEXT       = 0x9AA4B4
local DEAD_TEXT_BOT   = 0x6E7186
local OVERKILL_STYLE_MAP = { crimson = 0, gold = 1, ember = 2, split = 3 }

-- Helper (part) chips under the boss bar: each HELPER_W wide, HELPER_GAP apart, HELPER_H high
-- (sync_helpers). A part's kill number hangs under its own chip (dispatch_floats), placed from the
-- same numbers: HELPER_FLOAT_X_INSET in from the chip's right edge (right-aligned with its HP digits),
-- HELPER_FLOAT_Y down from the chip row's top, which is the chip's top. A float is born at its anchor
-- and rises 30, so 76 has it from 48 to 18 under the 28-high chip. Above the chip is the boss band,
-- where it would read as the boss's own number (lane B580).
local HELPER_W, HELPER_GAP, HELPER_H = 220, 12, 28
local HELPER_FLOAT_X_INSET, HELPER_FLOAT_Y = 14, 76

-- Runtime cached state to avoid redundant draw calls & track created elements
local active_claims = {}
local active_fiend_groups = {}
local active_fiend_gen = {}
local active_peer_slots = {}
local active_co_slots = {}
local active_helper_slots = {}
local last_kill_route = {}
local last_lead_slot = nil
local last_main_stage = nil
local last_battle_id = 0
local last_layout_mode = nil
local last_action_actor = nil
local last_action_cmd = nil
local boss_group_created = false

local function cfg(key, fallback)
  local v = ffxu.settings[key]
  if v == nil then return fallback end
  return v
end

local function is_classic()
  return ffxu.state.look == "classic"
end

local function track_style()
  if not cfg("track_glass", true) then
    return "solid"
  end
  return cfg("track_tint", true) and "tinted_glass" or "glass"
end

local function overkill_style_idx()
  local s = cfg("overkill_style", "crimson")
  return OVERKILL_STYLE_MAP[s] or 0
end

local function set_claim(slot, want)
  if want and not active_claims[slot] then
    ffxu.ui.claim(slot, "all", 10)
    active_claims[slot] = true
  elseif not want and active_claims[slot] then
    ffxu.ui.unclaim(slot)
    active_claims[slot] = nil
  end
end

local function clear_all_claims()
  for slot, _ in pairs(active_claims) do
    ffxu.ui.unclaim(slot)
  end
  active_claims = {}
end

local function format_n0(n)
  n = math.max(0, math.floor(n or 0))
  local s = tostring(n)
  local out = s:reverse():gsub("(%d%d%d)", "%1,"):reverse()
  if out:sub(1, 1) == "," then out = out:sub(2) end
  return out
end

local function clear_peers()
  for i = 1, #active_peer_slots do
    local pfx = "peer_" .. i
    ffxu.draw.remove(pfx .. "_blade")
    ffxu.draw.remove(pfx .. "_od")
    ffxu.draw.remove(pfx .. "_name")
    ffxu.draw.remove(pfx .. "_nums")
  end
  active_peer_slots = {}
  ffxu.draw.remove("boss_peers_row")
end

local function clear_co_row()
  for i = 1, #active_co_slots do
    ffxu.draw.remove("co_" .. i)
  end
  active_co_slots = {}
  ffxu.draw.remove("boss_co_row")
end

local function clear_helpers()
  for i = 1, #active_helper_slots do
    ffxu.draw.remove("helper_" .. i)
  end
  active_helper_slots = {}
  ffxu.draw.remove("boss_helpers")
end

local function clear_single_bar_children()
  ffxu.draw.remove("boss_watermark")
  ffxu.draw.remove("boss_epithet")
  ffxu.draw.remove("boss_name")
  ffxu.draw.remove("boss_nums")
  ffxu.draw.remove("boss_blade")
  ffxu.draw.remove("boss_od")
end

local function clear_boss_ui()
  clear_single_bar_children()
  clear_peers()
  clear_co_row()
  clear_helpers()
  if boss_group_created then
    ffxu.draw.remove("boss")
    boss_group_created = false
  end
  last_lead_slot = nil
  last_main_stage = nil
  last_layout_mode = nil
end

local function clear_fiend_ui()
  for slot, _ in pairs(active_fiend_groups) do
    ffxu.draw.remove("fiend_" .. slot)
  end
  active_fiend_groups = {}
  active_fiend_gen = {}
end

local function clear_all_ui()
  ffxu.draw.clear()
  active_peer_slots = {}
  active_co_slots = {}
  active_helper_slots = {}
  active_fiend_groups = {}
  active_fiend_gen = {}
  last_kill_route = {}
  boss_group_created = false
  last_lead_slot = nil
  last_main_stage = nil
  last_layout_mode = nil
  clear_all_claims()
end

-- Sync single-boss or Layout C (Lead + co-boss row)
local function sync_boss_lead_row(bosses, gtitles, ending, hp_vis_mode, want_numbers, trk, hp_changed_events)
  if last_layout_mode == "peers" then
    clear_peers()
  end
  last_layout_mode = "lead_row"

  local lead = model.lead(st)
  if not lead then return end

  local multi = #bosses > 1
  local final_form = lead.stages > 1 and lead.stage >= lead.stages
  local hp_vis = model.is_hp_visible(hp_vis_mode, lead.revealed)
  local tier = cat.tier(lead.hp, lead.max_hp)
  local fill_pal = cat.tier_fill(tier, lead.stage, lead.stages, lead.monster_id)
  local theme_pal = cat.form_fill(lead.stage, lead.stages, lead.monster_id)
  local gems = cat.gems_for_boss(lead.stages, lead.monster_id)
  local epithet = multi and cat.lead_epithet(lead, gtitles) or cat.epithet(lead.monster_id, lead.stage, lead.stages, lead.scene)

  local od = model.od_for(st, lead.slot)
  local od_open = od and od.has and od.open
  local bar_y = 116
  local classic = is_classic()

  -- Main group
  ffxu.draw.group("boss", {
    anchor = "top",
    show = "battle",
    y = bar_y,
    auto_width = true,
    min_width = 480,
    max_width = 980,
    height = od_open and 112 or 104,
    visible = true,
    ending = ending,
    fade = 0.3,
    hold = 1.5,
    keep_for_floats = true,
    slide = 0.25,
    is_boss_band = true,
    scrim = true,
    owns = { battler = lead.slot, kind = "all", priority = 10 },
  })
  boss_group_created = true

  -- Phase change detection on main boss
  local phase_evt = nil
  if hp_changed_events then
    for i = 1, #hp_changed_events do
      local e = hp_changed_events[i]
      if e.type == "phase" and e.slot == lead.slot then phase_evt = e break end
    end
  end

  -- Watermark on final form (crimson soft glow behind boss name; fades in on final-form transition)
  ffxu.draw.text("boss_watermark", {
    group = "boss",
    text = "FINAL FORM",
    font = "cinzel",
    size = 54,
    letter_spacing = 14,
    align = "center",
    x = 0,
    y = 64,
    color = CRIMSON_RULE,
    watermark = true,
    opacity = final_form and 0.28 or 0,
    visible = final_form,
    phase = (phase_evt ~= nil and final_form),
  })

  local old_epithet = nil
  if phase_evt then
    old_epithet = cat.epithet(lead.monster_id, phase_evt.from_stage, lead.stages, lead.scene)
  end

  -- Epithet (1.5x reference letter spacing so Cinzel subtitle clearly breathes; shrinks to fit plate on long titles)
  ffxu.draw.text("boss_epithet", {
    group = "boss",
    text = epithet or "",
    old_text = old_epithet or "",
    font = "cinzel",
    size = 15.6,
    letter_spacing = 7.5,
    plate_margin = 40,
    min_scale = 0.6,
    align = "center",
    x = 0,
    y = 19,
    color = final_form and CRIMSON_EPITHET or GOLD_EPITHET,
    visible = (epithet ~= nil and epithet ~= ""),
    phase = phase_evt ~= nil,
    phase_to_final = phase_evt and phase_evt.to_final or false,
  })

  -- Boss name + Herald ornamental flourishes (4-stop silver-to-theme vertical gradient)
  local ngrad = cat.name_gradient(lead.monster_id, lead.stage, lead.stages)
  local lead_dead = lead.hp <= 0
  ffxu.draw.text("boss_name", {
    group = "boss",
    text = lead.name,
    font = "cinzel",
    size = 36,
    letter_spacing = 3.6,
    align = "center",
    x = 0,
    y = 58,
    min_scale = 0.8,
    uppercase = true,
    color = lead_dead and DEAD_TEXT or ngrad.top,
    color_mid = lead_dead and 0x848A9D or ngrad.mid,
    color_low = lead_dead and 0x777C8F or ngrad.low,
    color_bottom = lead_dead and DEAD_TEXT_BOT or ngrad.bot,
    flourish = true,
    flourish_curls = true,
    flourish_color = final_form and CRIMSON_RULE or GOLD_RULE,
    flourish_y = 45,
    flourish_gap = 26,
    flourish_inset = 60,
    visible = true,
  })

  -- HP numbers (right-aligned above blade right edge; hidden when hp_numbers off OR HP hidden by Sensor rule)
  local show_nums = want_numbers and hp_vis and lead.max_hp > 0
  local num_color = INK_TEXT
  if lead.hp <= 0 then num_color = DEAD_TEXT
  elseif tier == "wounded" then num_color = 0xFFD27A
  elseif tier == "low" then num_color = 0xFFA070
  elseif tier == "critical" then num_color = 0xFFB4A8
  end

  ffxu.draw.text("boss_nums", {
    group = "boss",
    use_count = true,
    count = lead.hp,
    count_bar = "boss_blade",
    suffix = " / " .. format_n0(lead.max_hp),
    font = "barlow",
    suffix_font = "barlow-semibold",
    size = 21,
    suffix_size = 15,
    letter_spacing = 0.4,
    align = "right",
    x = -10,
    y = 70,
    color = num_color,
    suffix_color = MUTE_TEXT,
    float_channel = "boss",
    visible = show_nums,
  })

  -- Main Herald blade
  local snap_blade = (last_lead_slot ~= lead.slot) or (last_battle_id ~= st.battle)
  local shatter_blade = false
  if hp_changed_events then
    for i = 1, #hp_changed_events do
      local e = hp_changed_events[i]
      if (e.type == "kill" or e.type == "overkill") and not e.promote and e.slot == lead.slot then
        shatter_blade = true
      end
    end
  end

  ffxu.draw.bar("boss_blade", {
    group = "boss",
    shape = "tapered",
    x = 0,
    y = 77,
    width = 0,
    height = 16,
    tip = 16,
    rim = 3,
    hp = lead.hp,
    max_hp = lead.max_hp,
    value = lead.max_hp > 0 and (lead.hp / lead.max_hp) or 0,
    visible = true,
    hide_fill = not hp_vis,
    fill = fill_pal,
    track = trk,
    tint_color = theme_pal[2],
    rim_color = final_form and CRIMSON_RIM or STEEL_RIM,
    rim_width = 1.0,
    rim_alpha = 0.78,
    chip = true,
    chip_sparks = true,
    lead_edge = true,
    top_sheen = true,
    left_shade = true,
    critical_pulse = (tier == "critical"),
    notches = true,
    ticks = (lead.stages > 1) and { 0.25, 0.75 } or { 0.25, 0.5, 0.75 },
    stage = lead.stage,
    stages = lead.stages,
    final_form = final_form,
    gems = gems,
    refill = phase_evt ~= nil,
    refill_to_final = phase_evt and phase_evt.to_final or false,
    shatter = shatter_blade and hp_vis,
    snap = snap_blade,
  })

  -- Boss Overdrive bar (when active for lead boss)
  if od and od.has then
    ffxu.draw.bar("boss_od", {
      group = "boss",
      shape = "tapered",
      x = 16,
      y = 105,
      width = 0,
      height = 6,
      tip = 6,
      rim = 1,
      value = od.max > 0 and (od.charge / od.max) or 0,
      -- review B429: a dead owner's gauge is not drawn (the band keeps its room until it fades, so nothing jumps)
      visible = od.open and not lead_dead,
      hide_fill = false,
      horizontal = true,
      fill_left = 0xFFD200,
      fill_right = 0xFF8A00,
      full_color = 0xFF5300,
      full_glow = true,
      is_full = od.full,
      track = "solid",
      track_color = 0x1A1A1A,
      rim_color = 0x000000,
      rim_width = 1,
      rim_alpha = 1,
      chip = false,
      chip_sparks = false,
      lead_edge = false,
      top_sheen = false,
      left_shade = false,
      notches = false,
      smooth_rise = 0.6,
      smooth_fall = 0.7,
      snap = snap_blade,
    })
  else
    ffxu.draw.remove("boss_od")
  end

  -- Co-boss row (Layout C)
  local co_n = #st.row
  if co_n > 0 then
    local row_y = od_open and 120 or 112
    local gap = 16
    local pw = (co_n <= 2) and 400 or 276
    local total_w = co_n * pw + (co_n - 1) * gap
    ffxu.draw.group("boss_co_row", {
      parent = "boss",
      anchor = "top",
      show = "battle",
      x = 0,
      y = row_y,
      width = total_w,
      height = 50,
      visible = true,
      ending = ending,
      fade = 0.3,
      hold = 1.5,
      keep_for_floats = true,
    })
    -- Remove any excess co plates
    for i = co_n + 1, #active_co_slots do
      ffxu.draw.remove("co_" .. i)
    end
    active_co_slots = {}
    for i = 1, co_n do
      local bi = st.row[i]
      local cb = bosses[bi]
      if cb then
        active_co_slots[i] = cb.slot
        local chp_vis = model.is_hp_visible(hp_vis_mode, cb.revealed)
        local ctier = cat.tier(cb.hp, cb.max_hp)
        local cfill = cat.tier_fill(ctier, cb.stage, cb.stages, cb.monster_id)
        local cgem = cat.gem_colors(1, 1, cb.monster_id)
        local cod = model.od_for(st, cb.slot)
        ffxu.draw.plate("co_" .. i, {
          group = "boss_co_row",
          style = "co_boss",
          x = (i - 1) * (pw + gap),
          y = 0,
          width = pw,
          height = 50,
          visible = true,
          hide_fill = not chp_vis,
          dead = cb.hp <= 0,
          absent = not cb.present,
          name = cb.name,
          hp = cb.hp,
          max_hp = cb.max_hp,
          value = cb.max_hp > 0 and (cb.hp / cb.max_hp) or 0,
          show_name = true,
          show_hp = want_numbers and chp_vis,
          show_max_hp = want_numbers and chp_vis,
          font_name = "cinzel",
          font_num = "barlow",
          name_size = 17,
          hp_size = 19,
          fill = cfill,
          rim_color = STEEL_RIM,
          chip = true,
          has_gem = true,
          gem = cgem,
          has_od = cod and cod.has and cod.open or false,
          od_value = (cod and cod.has and cod.max > 0) and (cod.charge / cod.max) or 0,
          od_full = cod and cod.full or false,
          track = trk,
          tint_color = cfill[2],
          snap = (last_battle_id ~= st.battle),
        })
      end
    end
  else
    clear_co_row()
  end

  last_lead_slot = lead.slot
  last_main_stage = lead.stage
end

-- Sync Multi-boss Layout D (Peers: group header + equal side-by-side blades)
local function sync_boss_peers(bosses, gtitles, ending, hp_vis_mode, want_numbers, trk, hp_changed_events)
  if last_layout_mode ~= "peers" then
    clear_single_bar_children()
    clear_co_row()
  end
  last_layout_mode = "peers"

  local n = #bosses
  local any_od = false
  for i = 1, n do
    local od = model.od_for(st, bosses[i].slot)
    if od and od.has and od.open then any_od = true break end
  end

  local bar_y = 116
  local classic = is_classic()
  local title = gtitles and gtitles.title or bosses[1].name
  local subtitle = gtitles and gtitles.subtitle or ""

  ffxu.draw.group("boss", {
    anchor = "top",
    show = "battle",
    y = bar_y,
    auto_width = true,
    min_width = 560,
    max_width = 980,
    height = any_od and 118 or 106,
    visible = true,
    ending = ending,
    fade = 0.3,
    hold = 1.5,
    keep_for_floats = true,
    slide = 0.25,
    is_boss_band = true,
    scrim = true,
    owns = { battler = bosses[1].slot, kind = "all", priority = 10 },
  })
  boss_group_created = true

  ffxu.draw.text("boss_epithet", {
    group = "boss",
    text = subtitle,
    font = "cinzel",
    size = 15.6,
    letter_spacing = 7.5,
    plate_margin = 40,
    min_scale = 0.6,
    align = "center",
    x = 0,
    y = 19,
    color = GOLD_EPITHET,
    visible = subtitle ~= "",
  })

  ffxu.draw.text("boss_name", {
    group = "boss",
    text = title,
    font = "cinzel",
    size = 34,
    letter_spacing = 3.4,
    align = "center",
    x = 0,
    y = 56,
    min_scale = 0.8,
    uppercase = true,
    color = 0xFFFFFF,
    color_mid = 0xE6E9F6,
    color_low = 0xC8CDE6,
    color_bottom = 0xAEB5D6,
    flourish = true,
    flourish_curls = true,
    flourish_color = GOLD_RULE,
    flourish_y = 45,
    flourish_gap = 26,
    flourish_inset = 60,
    visible = true,
  })

  -- Clean up excess peers
  for i = n + 1, #active_peer_slots do
    local pfx = "peer_" .. i
    ffxu.draw.remove(pfx .. "_blade")
    ffxu.draw.remove(pfx .. "_od")
    ffxu.draw.remove(pfx .. "_name")
    ffxu.draw.remove(pfx .. "_nums")
  end
  active_peer_slots = {}

  local gap = 22
  local ref_w = 860
  local bw = (ref_w - (n - 1) * gap) / n
  ffxu.draw.group("boss_peers_row", {
    parent = "boss",
    anchor = "top",
    show = "battle",
    x = 0,
    y = 64,
    width = ref_w,
    height = any_od and 56 or 44,
    visible = true,
    ending = ending,
    fade = 0.3,
    hold = 1.5,
    keep_for_floats = true,
  })
  for i = 1, n do
    local b = bosses[i]
    active_peer_slots[i] = b.slot
    local pfx = "peer_" .. i
    local bx = (i - 1) * (bw + gap)
    local is_primary = (i == st.primary)
    local hp_vis = model.is_hp_visible(hp_vis_mode, b.revealed)
    local tier = cat.tier(b.hp, b.max_hp)
    local fill_pal = cat.tier_fill(tier, b.stage, b.stages, b.monster_id)
    local od = model.od_for(st, b.slot)

    ffxu.draw.text(pfx .. "_name", {
      group = "boss_peers_row",
      text = b.name,
      font = "cinzel",
      size = 17,
      letter_spacing = 2,
      align = "left",
      x = bx + 14,
      y = 18,
      uppercase = true,
      color = b.hp <= 0 and DEAD_TEXT or (is_primary and 0xFFFFFF or 0xC8CEDE),
      visible = true,
    })

    local show_nums = want_numbers and hp_vis and b.max_hp > 0
    ffxu.draw.text(pfx .. "_nums", {
      group = "boss_peers_row",
      use_count = true,
      count = b.hp,
      suffix = " / " .. format_n0(b.max_hp),
      font = "barlow",
      suffix_font = "barlow-semibold",
      size = 19,
      suffix_size = 13,
      letter_spacing = 0.3,
      align = "right",
      x = bx + bw - 10 - ref_w,
      y = 18,
      color = b.hp <= 0 and DEAD_TEXT or INK_TEXT,
      suffix_color = MUTE_TEXT,
      float_channel = "peer_" .. i,
      visible = show_nums,
    })

    local shatter_peer = false
    if hp_changed_events then
      for ei = 1, #hp_changed_events do
        local e = hp_changed_events[ei]
        if (e.type == "kill" or e.type == "overkill") and not e.promote and e.slot == b.slot then
          shatter_peer = true
          break
        end
      end
    end

    ffxu.draw.bar(pfx .. "_blade", {
      group = "boss_peers_row",
      shape = "tapered",
      x = bx,
      y = 25,
      width = bw,
      height = 14,
      tip = 12,
      rim = 3,
      hp = b.hp,
      max_hp = b.max_hp,
      value = b.max_hp > 0 and (b.hp / b.max_hp) or 0,
      visible = true,
      hide_fill = not hp_vis,
      fill = fill_pal,
      track = trk,
      tint_color = fill_pal[2],
      rim_color = STEEL_RIM,
      rim_width = 1.2,
      rim_alpha = is_primary and 0.95 or 0.65,
      rim_glow_color = fill_pal[1],
      rim_glow = (is_primary and b.hp > 0) and 0.85 or 0,
      chip = true,
      chip_sparks = true,
      lead_edge = true,
      top_sheen = true,
      left_shade = true,
      critical_pulse = (tier == "critical"),
      notches = false,
      shatter = shatter_peer and hp_vis,
      snap = (last_battle_id ~= st.battle),
    })

    -- review B429: as the lead's: a dead owner's gauge is not drawn, the row keeps its room
    if od and od.has and od.open and b.hp > 0 then
      ffxu.draw.bar(pfx .. "_od", {
        group = "boss_peers_row",
        shape = "tapered",
        x = bx + 10,
        y = 47,
        width = bw - 20,
        height = 5,
        tip = 5,
        rim = 1,
        value = od.max > 0 and (od.charge / od.max) or 0,
        visible = true,
        hide_fill = false,
        horizontal = true,
        fill_left = 0xFFD200,
        fill_right = 0xFF8A00,
        full_color = 0xFF5300,
        full_glow = true,
        is_full = od.full,
        track = "solid",
        track_color = 0x1A1A1A,
        rim_color = 0x000000,
        rim_width = 1,
        chip = false,
        notches = false,
        smooth_rise = 0.6,
        smooth_fall = 0.7,
        snap = (last_battle_id ~= st.battle),
      })
    else
      ffxu.draw.remove(pfx .. "_od")
    end
  end
end

-- Sync Helper row (centered under boss blade / co-boss row)
local function sync_helpers(ending, hp_vis_mode, want_numbers, layout_mode)
  local n = #st.helpers
  if n == 0 then
    clear_helpers()
    return
  end

  local lead = model.lead(st)
  local od = lead and model.od_for(st, lead.slot)
  local od_open = od and od.has and od.open
  local y_off = 109
  if layout_mode == "peers" then
    y_off = od_open and 126 or 114
  elseif #st.row > 0 then
    y_off = od_open and 180 or 172
  elseif od_open then
    y_off = 118
  end

  local hw = HELPER_W
  local gap = HELPER_GAP
  local total_w = n * hw + (n - 1) * gap

  ffxu.draw.group("boss_helpers", {
    parent = "boss",
    anchor = "top",
    show = "battle",
    x = 0,
    y = y_off,
    width = total_w,
    height = 30,
    visible = true,
    ending = ending,
    fade = 0.3,
    hold = 1.5,
    keep_for_floats = true,
  })

  for i = n + 1, #active_helper_slots do
    ffxu.draw.remove("helper_" .. i)
  end
  active_helper_slots = {}

  for i = 1, n do
    local h = st.helpers[i]
    active_helper_slots[i] = h.slot
    local hp_vis = model.is_hp_visible(hp_vis_mode, h.revealed)
    local tier = cat.tier(h.hp, h.max_hp)
    local fill_pal = cat.helper_fill(tier)
    ffxu.draw.plate("helper_" .. i, {
      group = "boss_helpers",
      style = "ink",
      x = (i - 1) * (hw + gap),
      y = 0,
      width = hw,
      height = HELPER_H,
      visible = true,
      hide_fill = not hp_vis,
      compact = false,
      dead = h.hp <= 0,
      absent = not h.present,
      name = h.name,
      hp = h.hp,
      max_hp = h.max_hp,
      value = h.max_hp > 0 and (h.hp / h.max_hp) or 0,
      show_name = true,
      show_hp = want_numbers and hp_vis,
      font_name = "cinzel",
      font_num = "barlow",
      name_size = 14,
      hp_size = 17,
      fill = fill_pal,
      rim_color = STEEL_RIM,
      chip = true,
      snap = (last_battle_id ~= st.battle),
    })
  end
end

-- Sync Fiend plates (head-anchored groups for ordinary enemies)
local function sync_fiends(hp_vis_mode)
  if not cfg("fiends", true) then
    clear_fiend_ui()
    return
  end

  local theme = cfg("fiend_theme", "ink")
  local compact_thresh = cfg("fiend_compact", 4)
  local vis_mode = cfg("fiend_visibility", "always")
  local show_name = cfg("fiend_show_name", true)
  local show_hp = cfg("fiend_show_hp", true)
  local overlap = cfg("fiend_overlap", "stack")
  local avoid_hud = cfg("fiend_hud", "move_up")

  local living = 0
  for _, f in pairs(st.fiends) do
    if f.live then living = living + 1 end
  end
  local crowd_compact = (compact_thresh > 0) and (living >= compact_thresh)

  local kept = {}
  for slot, f in pairs(st.fiends) do
    local allow = true
    if vis_mode == "after_hit_or_target" then
      allow = f.seen or not f.live
    elseif vis_mode == "targeted_only" then
      allow = f.targeted or not f.live
    end

    if allow then
      kept[slot] = true
      local gid = "fiend_" .. slot
      local hp_vis = model.is_hp_visible(hp_vis_mode, f.revealed)
      local tier = cat.tier(f.hp, f.max_hp)
      local fill_pal = cat.helper_fill(tier)
      -- Keep non-compact when HP is hidden under Sensor mode so name & frame stay clearly legible
      local is_compact = crowd_compact and (not f.targeted) and hp_vis

      ffxu.draw.group(gid, {
        follow = slot,
        show = "battle",
        x = 0,
        y = 0,
        width = 200,
        height = 26,
        gap = 8,
        visible = true,
        ending = (not st.open) or (not f.live),
        fade = 0.25,
        hold = 0.9,
        keep_for_floats = true,
        avoid_hud = avoid_hud,
        hud_fade = 0.4,
        overlap = overlap,
        owns = f.live and { battler = slot, kind = "all", priority = 10 } or false,
      })

      local snap_fiend = (not active_fiend_groups[slot]) or (active_fiend_gen[slot] ~= (f.wave_gen or 0))
      ffxu.draw.plate("fiend_p_" .. slot, {
        group = gid,
        style = theme,
        x = 0,
        y = 0,
        width = 200,
        compact_width = 112,
        height = 26,
        visible = true,
        hide_fill = not hp_vis,
        compact = is_compact,
        dead = not f.live or f.hp <= 0,
        absent = false,
        name = f.name,
        hp = f.hp,
        max_hp = f.max_hp,
        value = f.max_hp > 0 and (f.hp / f.max_hp) or 0,
        show_name = show_name,
        show_hp = show_hp and hp_vis,
        font_name = "cinzel",
        font_num = "barlow",
        name_size = 12.5,
        hp_size = 14.5,
        fill = fill_pal,
        rim_color = STEEL_RIM,
        chip = true,
        snap = snap_fiend,
      })
      active_fiend_groups[slot] = true
      active_fiend_gen[slot] = f.wave_gen or 0
    end
  end

  for slot, _ in pairs(active_fiend_groups) do
    if not kept[slot] then
      ffxu.draw.remove("fiend_" .. slot)
      active_fiend_groups[slot] = nil
      active_fiend_gen[slot] = nil
    end
  end
end

-- Dispatch floating damage/heal/kill/overkill cues (only when HP is visible for that target)
local function dispatch_floats(events, hp_vis_mode, prev_lead_slot)
  if not events or #events == 0 then return end
  local ov_style = overkill_style_idx()
  local bosses = model.bosses(st)
  local layout_mode = (#bosses > 1 and cfg("multiboss_layout", "lead_row") == "peers") and "peers" or "lead_row"
  local lead = model.lead(st)

  local function emit_float(group_id, channel_id, e, flt_scale, ax, ay)
    local spec = {
      channel = channel_id, value = e.value, kind = e.type,
      overkill_style = ov_style, scale = flt_scale, promote = e.promote == true,
    }
    -- B580: with an anchor (a part chip's kill number) the float hangs there instead of over the chip's text
    if ax then spec.x = ax; spec.y = ay end
    ffxu.draw.float(group_id, spec)
    if (e.type == "kill" or e.type == "overkill") and not e.promote then
      last_kill_route[e.slot] = { group = group_id, channel = channel_id, scale = flt_scale, x = ax, y = ay }
    end
  end

  for i = 1, #events do
    local e = events[i]
    local is_kill = (e.type == "kill" or e.type == "overkill")
    if (e.type == "hit" or e.type == "heal" or is_kill)
        and model.is_hp_visible(hp_vis_mode, e.revealed) then
      if e.promote == true and last_kill_route[e.slot] then
        local r = last_kill_route[e.slot]
        emit_float(r.group, r.channel, e, r.scale, r.x, r.y)
      elseif e.role == "main" or e.role == "co" then
        if cfg("boss_bar", true) then
          if layout_mode == "peers" then
            for k = 1, #bosses do
              if bosses[k].slot == e.slot then
                emit_float("boss_peers_row", "peer_" .. k, e, 19 / 21)
                break
              end
            end
          elseif (lead and lead.slot == e.slot) or (is_kill and prev_lead_slot == e.slot) then
            emit_float("boss", "boss", e, 1.0)
          elseif is_kill then
            for k = 1, #active_co_slots do
              if active_co_slots[k] == e.slot then
                emit_float("boss_co_row", "co_" .. k, e, 19 / 21)
                break
              end
            end
          end
        end
      elseif e.role == "helper" then
        if cfg("boss_bar", true) and is_kill then
          for k = 1, #active_helper_slots do
            if active_helper_slots[k] == e.slot then
              -- B580: under chip k, right-aligned with its HP digits (see HELPER_FLOAT_* above)
              emit_float("boss_helpers", "helper_" .. k, e, 17 / 21,
                (k - 1) * (HELPER_W + HELPER_GAP) + HELPER_W - HELPER_FLOAT_X_INSET, HELPER_FLOAT_Y)
              break
            end
          end
        end
      elseif e.role == "fiend" then
        if cfg("fiends", true) and active_fiend_groups[e.slot] then
          emit_float("fiend_" .. e.slot, "fiend_p_" .. e.slot, e, 14.5 / 21)
        end
      end
    end
  end
end

-- Sync claims so we take priority over `encounters` HP labels & native fallback OD gauge
local function sync_claims()
  local want = {}
  if st.open then
    if cfg("boss_bar", true) and st.main then
      local bosses = model.bosses(st)
      for i = 1, #bosses do
        if bosses[i].present and bosses[i].hp > 0 then want[bosses[i].slot] = true end
      end
      for i = 1, #st.helpers do
        if st.helpers[i].present and st.helpers[i].hp > 0 then want[st.helpers[i].slot] = true end
      end
    end
    if cfg("fiends", true) then
      for slot, f in pairs(st.fiends) do
        if f.live and active_fiend_groups[slot] then want[slot] = true end
      end
    end
  end
  for slot, _ in pairs(want) do set_claim(slot, true) end
  for slot, _ in pairs(active_claims) do
    if not want[slot] then set_claim(slot, false) end
  end
end

local function sync_all(events, prev_lead_slot)
  local hp_vis_mode = cfg("hp_visibility", "all")
  local want_numbers = cfg("hp_numbers", true)
  local trk = track_style()

  if st.main and cfg("boss_bar", true) then
    local bosses = model.bosses(st)
    local gtitles = model.bosses(st) and cat.group_titles(bosses) or nil
    local ending = model.ending(st)
    local layout_mode = (#bosses > 1 and cfg("multiboss_layout", "lead_row") == "peers") and "peers" or "lead_row"
    if layout_mode == "peers" then
      sync_boss_peers(bosses, gtitles, ending, hp_vis_mode, want_numbers, trk, events)
    else
      sync_boss_lead_row(bosses, gtitles, ending, hp_vis_mode, want_numbers, trk, events)
    end
    sync_helpers(ending, hp_vis_mode, want_numbers, layout_mode)
  else
    clear_boss_ui()
  end

  sync_fiends(hp_vis_mode)
  sync_claims()
  dispatch_floats(events, hp_vis_mode, prev_lead_slot)
  last_battle_id = st.battle
end

local _enemy_buf = {}
local _enemy_pool = {}

local function collect_enemies()
  local list = ffxu.state.enemies or ffxu.state.battlers
  local n = 0
  if list then
    for i = 1, #list do
      local b = list[i]
      if b and b.enemy and b.monster_id then
        n = n + 1
        local e = _enemy_pool[n]
        if not e then
          e = {}
          _enemy_pool[n] = e
        end
        e.slot = b.index
        e.monster_id = b.monster_id
        e.name = b.name or ""
        e.hp = b.raw_hp or b.hp or 0
        e.max_hp = b.raw_max_hp or b.max_hp or 0
        e.dead = b.dead == true
        e.revealed = b.revealed == true
        e.targetable = b.targetable == true
        e.targeted = b.targeted == true
        e.overkill = b.overkill == true
        -- lane B429: raw numbers (API 15) keep a shown gauge filling while the game hides its own limit bar
        -- (summons, aeon attacks, aeon overdrives); limit_bar only decides when a gauge first appears
        e.od = b.raw_limit or b.limit or 0
        e.od_max = b.raw_limit_max or b.limit_max or 0
        e.od_shown = b.limit_bar == true
        e.on_screen = b.x ~= nil
        _enemy_buf[n] = e
      end
    end
  end
  for i = #_enemy_buf, n + 1, -1 do
    _enemy_buf[i] = nil
  end
  return _enemy_buf
end

-- Declare Settings › Mods controls (live updates + persisted to <data>/mod-settings/boss-bars.toml)
local function on_setting_change()
  if st.main or next(st.fiends) ~= nil then
    sync_all(nil)
  else
    sync_claims()
  end
end

ffxu.ui.settings({
  {
    key = "hp_visibility",
    label = "HP visibility",
    description = "Show HP fill and numbers always, or only with Sensor / Scan.",
    kind = "choice",
    choices = { "all", "sensor" },
    labels = { "Show all HP", "Only with Sensor/Scan" },
    default = "all",
    on_change = on_setting_change,
  },
  {
    key = "boss_bar",
    label = "Boss bar",
    description = "Show the Herald boss HP bar, phases, and Overdrive gauge.",
    kind = "bool",
    default = true,
    on_change = on_setting_change,
  },
  {
    key = "hp_numbers",
    label = "Boss HP numbers",
    description = "Show current / max HP digits on the boss bar.",
    kind = "bool",
    default = true,
    on_change = on_setting_change,
  },
  {
    key = "multiboss_layout",
    label = "Multi-boss layout",
    description = "Lead + co-boss row, or equal side-by-side peer blades.",
    kind = "choice",
    choices = { "lead_row", "peers" },
    labels = { "Lead + row", "Peers" },
    default = "lead_row",
    on_change = on_setting_change,
  },
  {
    key = "overkill_style",
    label = "Overkill banner",
    description = "Visual style of the OVERKILL floating cue.",
    kind = "choice",
    choices = { "crimson", "gold", "ember", "split" },
    labels = { "Crimson Radiance", "Gilded Break", "Crimson Shatter", "Radiant" },
    default = "crimson",
    on_change = on_setting_change,
  },
  {
    key = "track_glass",
    label = "Frosted glass track",
    description = "Blur the live scene behind the empty HP bar track.",
    kind = "bool",
    default = true,
    on_change = on_setting_change,
  },
  {
    key = "track_tint",
    label = "Tint glass to boss",
    description = "Wash the frosted glass track with the boss's colour.",
    kind = "bool",
    default = true,
    on_change = on_setting_change,
  },
  {
    key = "fiends",
    label = "Fiend plates",
    description = "Show anchored HP plates over ordinary enemies.",
    kind = "bool",
    default = true,
    on_change = on_setting_change,
  },
  {
    key = "fiend_theme",
    label = "Fiend plate style",
    description = "Visual style for ordinary enemy plates.",
    kind = "choice",
    choices = { "ink", "tile", "numbers", "bare" },
    labels = { "Ink", "Tile", "Numbers", "Bare" },
    default = "ink",
    on_change = on_setting_change,
  },
  {
    key = "fiend_compact",
    label = "Compact crowd size",
    description = "Shrink unfocused fiend plates when this many enemies are alive (0 = off).",
    kind = "int",
    min = 0,
    max = 8,
    step = 1,
    default = 4,
    on_change = on_setting_change,
  },
  {
    key = "fiend_visibility",
    label = "Fiend visibility",
    description = "When to show ordinary enemy plates.",
    kind = "choice",
    choices = { "always", "after_hit_or_target", "targeted_only" },
    labels = { "Always", "After hit / target", "Targeted only" },
    default = "always",
    on_change = on_setting_change,
  },
  {
    key = "fiend_show_name",
    label = "Fiend names",
    description = "Show enemy names on fiend plates.",
    kind = "bool",
    default = true,
    on_change = on_setting_change,
  },
  {
    key = "fiend_show_hp",
    label = "Fiend HP numbers",
    description = "Show enemy HP digits on fiend plates.",
    kind = "bool",
    default = true,
    on_change = on_setting_change,
  },
  {
    key = "fiend_overlap",
    label = "Fiend overlap",
    description = "How overlapping fiend plates resolve.",
    kind = "choice",
    choices = { "stack", "fade" },
    labels = { "Stack", "Fade" },
    default = "stack",
    on_change = on_setting_change,
  },
  {
    key = "fiend_hud",
    label = "Fiend HUD collision",
    description = "What fiend plates do when colliding with battle HUD.",
    kind = "choice",
    choices = { "move_up", "fade", "hide" },
    labels = { "Move up", "Fade", "Hide" },
    default = "move_up",
    on_change = on_setting_change,
  },
})

-- Battle event hooks
ffxu.on("battle_start", function()
  clear_all_ui()
  last_action_actor = nil
  last_action_cmd = nil
  local now_ms = (ffxu.state.game_time or 0) * 1000
  model.battle_start(st, ffxu.state.battle_scene or 0, now_ms)
  local enemies = collect_enemies()
  if #enemies > 0 then
    model.update(st, enemies, now_ms)
    sync_all(st.events)
  end
end)

ffxu.on("battle_end", function()
  model.battle_end(st)
  sync_all(nil)
end)

ffxu.on("damage", function(who, amount, kind)
  if not st.open or not who then return end
  local now_ms = (ffxu.state.game_time or 0) * 1000
  if kind == "overkill" then
    model.note_overkill(st, who, now_ms)
  end
  if not amount or amount <= 0 then return end
  if kind ~= "hp" and kind ~= "overkill" then return end
  local target_enemy = nil
  local battlers = ffxu.state.battlers
  if battlers then
    for i = 1, #battlers do
      if battlers[i].index == who then
        target_enemy = battlers[i].enemy == true
        break
      end
    end
  end
  -- A killed foe can clear STAT_INBATTLE (+0xdc8) before this callback reads battlers; slots >= 20 are always enemies.
  if target_enemy == nil then
    target_enemy = who >= 20
  end
  model.note_damage(st, who, amount, ffxu.state.acting_actor, target_enemy, now_ms)
end)

ffxu.on("update", function()
  local in_battle = ffxu.state.battle == true
  if not in_battle then
    if st.open then
      model.battle_end(st)
      sync_all(nil)
    end
    return
  end

  local now_ms = (ffxu.state.game_time or 0) * 1000
  if not st.open then
    -- Mod reloaded or enabled mid-battle: attach cleanly to the active fight
    clear_all_ui()
    model.battle_start(st, ffxu.state.battle_scene or 0, now_ms)
  end

  -- Track acting actor/command edges for Delta Attack joint threat credit
  local act = ffxu.state.acting_actor
  local cmd = ffxu.state.acting_command
  if cmd ~= last_action_cmd and cmd ~= nil then
    model.note_action(st, cmd, now_ms)
  elseif act ~= last_action_actor and act ~= nil then
    model.note_turn_start(st)
  end
  last_action_actor = act
  last_action_cmd = cmd

  local prev_lead = model.lead(st)
  local prev_lead_slot = prev_lead and prev_lead.slot or nil
  local enemies = collect_enemies()
  local changed = model.update(st, enemies, now_ms)
  if changed or #st.events > 0 then
    sync_all(st.events, prev_lead_slot)
  end
end)

ffxu.on("look_changed", function()
  if st.main or next(st.fiends) ~= nil then
    sync_all(nil)
  end
end)

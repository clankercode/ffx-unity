-- Mix Tracker (FFXU's own Lua mod, API 26):
-- Observes Rikku's Mix Overdrive as you use it, records discovered pair -> result recipes in ffxu.store
-- (keep_store = true), and displays a draggable, collapsible, scrollable battle tracker on Rikku's Mix menu
-- (and on toggle in battle). With Settings › Mods › "Allow cheat mods" enabled, also exposes the full 64-Mix
-- catalog from the game's table grouped into S/A/B/C/D/E tiers with top available S/A picks highlighted.
-- All item and Mix result names are read at run time from the game's localized text (zero game text stored here).

local Tiers = require("tiers")

local WINDOW_ID = "mix-tracker"
local CARDS_ID = "mix-cards"
local TOP_CARDS_ID = "mix-top-cards"

local DEFAULT_WIDTH = 440
local DEFAULT_MAX_HEIGHT = 430
local DEFAULT_CARDS_HEIGHT = 240
local CHEAT_TOP_LIMIT = 4

local COLOR_READY = "#a3ffb0"
local COLOR_SHORT = "#ff9d8a"
local COLOR_CHIP_OK = "#84c8ba"
local COLOR_GOLD = "#ffe1aa"
local COLOR_MUTED = "#a3adae"

-- ---- Persistent store initialization -------------------------------------------------------------------------------

if type(ffxu.store.seen) ~= "table" then ffxu.store.seen = {} end
if ffxu.store.tab ~= "seen" and ffxu.store.tab ~= "all" then
  ffxu.store.tab = ffxu.settings.open_on_cheat_tab == true and "all" or "seen"
end
if type(ffxu.store.tier_filter) ~= "string" then ffxu.store.tier_filter = "ALL" end
if type(ffxu.store.collapsed) ~= "boolean" then ffxu.store.collapsed = false end

-- ---- Runtime state (event-driven; zero per-frame handlers) ---------------------------------------------------------

local pinned = false
local window_open = false
local seen_version = 1
local selected_result = 0
local last_sig = ""
local draw

local function pair_key(a, b)
  if a <= b then return string.format("%d:%d", a, b) end
  return string.format("%d:%d", b, a)
end

local function item_count(counts, item_id)
  if not counts then return 0 end
  return counts[item_id] or 0
end

local function can_make_pair(a, b, counts)
  local ca = item_count(counts, a)
  if a == b then return ca >= 2, ca, ca end
  local cb = item_count(counts, b)
  return (ca >= 1 and cb >= 1), ca, cb
end

local function pair_stock(a, b, counts)
  local ca = item_count(counts, a)
  if a == b then return math.floor(ca / 2) end
  local cb = item_count(counts, b)
  return ca < cb and ca or cb
end

local function safe_item_name(id)
  local name = ffxu.mix.item_name(id)
  if name and name ~= "" then return name end
  return string.format("Item #%d", bit32.band(id, 0x0fff))
end

local function safe_cmd_name(id)
  local name = ffxu.mix.command_name(id)
  if name and name ~= "" then return name end
  return string.format("Mix 0x%04x", id)
end

local function make_pair_chips(a, a_name, ca, b, b_name, cb, extra_more, muted_row)
  local need_same = (a == b)
  local a_ok = need_same and (ca >= 2) or (ca >= 1)
  local b_ok = need_same and (cb >= 2) or (cb >= 1)
  local chips = {
    {
      text = string.format("%s ×%d", a_name, ca),
      color = a_ok and COLOR_CHIP_OK or (muted_row and COLOR_MUTED or COLOR_SHORT),
      muted = not a_ok,
    },
    {
      text = string.format("%s ×%d", b_name, cb),
      color = b_ok and COLOR_CHIP_OK or (muted_row and COLOR_MUTED or COLOR_SHORT),
      muted = not b_ok,
    },
  }
  if extra_more and extra_more > 0 then
    chips[#chips + 1] = {
      text = string.format("+%d more", extra_more),
      color = COLOR_GOLD,
      muted = muted_row,
    }
  end
  return chips
end

-- ---- Seen recipes builder ------------------------------------------------------------------------------------------

local function build_seen_entries(counts)
  local by_result = {}
  local list = {}
  local total_pairs = 0

  for _, rec in pairs(ffxu.store.seen) do
    if type(rec) == "table" and type(rec.a) == "number" and type(rec.b) == "number" and type(rec.result) == "number" then
      total_pairs = total_pairs + 1
      local rid = rec.result
      local entry = by_result[rid]
      if not entry then
        local tier = Tiers.of(rid)
        entry = {
          result = rid,
          name = safe_cmd_name(rid),
          tier = tier,
          tier_rank = Tiers.rank(tier),
          available = false,
          available_count = 0,
          total_uses = 0,
          pairs = {},
        }
        by_result[rid] = entry
        list[#list + 1] = entry
      end
      local ok, ca, cb = can_make_pair(rec.a, rec.b, counts)
      local stock = pair_stock(rec.a, rec.b, counts)
      local p = {
        a = rec.a,
        b = rec.b,
        a_name = safe_item_name(rec.a),
        b_name = safe_item_name(rec.b),
        a_count = ca,
        b_count = cb,
        available = ok,
        stock = stock,
        count = rec.count or 1,
      }
      entry.pairs[#entry.pairs + 1] = p
      entry.total_uses = entry.total_uses + (rec.count or 1)
      if ok then
        entry.available = true
        entry.available_count = entry.available_count + 1
      end
    end
  end

  for i = 1, #list do
    local entry = list[i]
    table.sort(entry.pairs, function(x, y)
      if x.available ~= y.available then return x.available end
      if x.stock ~= y.stock then return x.stock > y.stock end
      if x.a ~= y.a then return x.a < y.a end
      return x.b < y.b
    end)
  end

  table.sort(list, function(x, y)
    if x.available ~= y.available then return x.available end
    if x.tier_rank ~= y.tier_rank then return x.tier_rank < y.tier_rank end
    if x.name ~= y.name then return x.name < y.name end
    return x.result < y.result
  end)

  return list, total_pairs
end

local function build_seen_cards(entries)
  local cards = {}
  local result_ids = {}
  local selected_idx = 0

  for i = 1, #entries do
    local e = entries[i]
    local best = e.pairs[1]
    local extra = (e.available and e.available_count or #e.pairs) - 1
    local sub = ""
    if e.result == selected_result then
      selected_idx = i
      local parts = { string.format("Used %d×", e.total_uses) }
      for k = 2, math.min(#e.pairs, 5) do
        local p = e.pairs[k]
        parts[#parts + 1] = string.format("%s + %s%s", p.a_name, p.b_name, p.available and " (ready)" or "")
      end
      if #e.pairs > 5 then parts[#parts + 1] = string.format("+%d more", #e.pairs - 5) end
      sub = table.concat(parts, " · ")
    end

    cards[i] = {
      badge = e.tier,
      badge_color = Tiers.color(e.tier),
      badge_text_color = Tiers.text_color(e.tier),
      title = e.name,
      mark = e.available and "READY" or "—",
      mark_color = e.available and COLOR_READY or COLOR_MUTED,
      chips = make_pair_chips(best.a, best.a_name, best.a_count, best.b, best.b_name, best.b_count, extra, not e.available),
      sub = sub,
      muted = not e.available,
      highlight = e.available and e.tier_rank <= 2,
    }
    result_ids[i] = e.result
  end

  return cards, result_ids, selected_idx
end

-- ---- Cheat catalog builder (requires Allow cheat mods) -------------------------------------------------------------

local function build_cheat_entries()
  local catalog = ffxu.mix.catalog()
  if not catalog then return nil end
  local entries = {}
  local ready_total = 0

  for i = 1, #catalog do
    local c = catalog[i]
    local tier = Tiers.of(c.result)
    local rank = Tiers.rank(tier)
    if c.available then ready_total = ready_total + 1 end
    entries[i] = {
      result = c.result,
      name = (c.name and c.name ~= "") and c.name or safe_cmd_name(c.result),
      tier = tier,
      tier_rank = rank,
      available = c.available == true,
      pair_count = c.pair_count or 0,
      available_count = c.available_count or 0,
      best_pair = c.best_pair,
      sample_pair = c.sample_pair,
      available_pairs = c.available_pairs,
    }
  end

  table.sort(entries, function(x, y)
    if x.available ~= y.available then return x.available end
    if x.tier_rank ~= y.tier_rank then return x.tier_rank < y.tier_rank end
    if x.name ~= y.name then return x.name < y.name end
    return x.result < y.result
  end)

  return entries, ready_total
end

local function build_cheat_cards(entries, tier_filter)
  local top_cards = {}
  local cards = {}
  local result_ids = {}
  local selected_idx = 0

  for i = 1, #entries do
    local e = entries[i]
    if e.available and e.tier_rank <= 2 and #top_cards < CHEAT_TOP_LIMIT and e.best_pair then
      local bp = e.best_pair
      local more = math.max(0, e.available_count - 1)
      top_cards[#top_cards + 1] = {
        badge = e.tier,
        badge_color = Tiers.color(e.tier),
        badge_text_color = Tiers.text_color(e.tier),
        title = e.name,
        mark = "READY",
        mark_color = COLOR_READY,
        chips = make_pair_chips(bp.a, bp.a_name, bp.a_count, bp.b, bp.b_name, bp.b_count, more, false),
        highlight = true,
        muted = false,
      }
    end

    if tier_filter == "ALL" or e.tier == tier_filter then
      local p = e.best_pair or e.sample_pair
      local extra = e.available and math.max(0, e.available_count - 1) or math.max(0, e.pair_count - 1)
      local sub = ""
      if e.result == selected_result then
        selected_idx = #cards + 1
        local all_pairs = ffxu.mix.pairs_for(e.result)
        if all_pairs and #all_pairs > 1 then
          local parts = {}
          for k = 2, math.min(#all_pairs, 5) do
            local ap = all_pairs[k]
            parts[#parts + 1] = string.format("%s + %s%s", ap.a_name, ap.b_name, ap.available and " ✓" or "")
          end
          if #all_pairs > 5 then parts[#parts + 1] = string.format("+%d more", #all_pairs - 5) end
          sub = "Also: " .. table.concat(parts, " · ")
        end
      end

      local chips = {}
      if p then
        chips = make_pair_chips(p.a, p.a_name, p.a_count, p.b, p.b_name, p.b_count, extra, not e.available)
      end

      cards[#cards + 1] = {
        badge = e.tier,
        badge_color = Tiers.color(e.tier),
        badge_text_color = Tiers.text_color(e.tier),
        title = e.name,
        mark = e.available and "READY" or string.format("%d pairs", e.pair_count),
        mark_color = e.available and COLOR_READY or COLOR_MUTED,
        chips = chips,
        sub = sub,
        muted = not e.available,
        highlight = e.available and e.tier_rank <= 2,
      }
      result_ids[#result_ids + 1] = e.result
    end
  end

  return top_cards, cards, result_ids, selected_idx
end

-- ---- Window rendering ----------------------------------------------------------------------------------------------

draw = function(force)
  local s = ffxu.state
  local want = s.battle and (s.mix_menu == true or pinned)

  if not want then
    if window_open then
      ffxu.ui.close(WINDOW_ID)
      window_open = false
      last_sig = ""
    end
    return
  end

  local cheats_ok = ffxu.cheats.allowed() == true
  local active_tab = (cheats_ok and ffxu.store.tab == "all") and "all" or "seen"
  local tier_filter = ffxu.store.tier_filter or "ALL"
  local inv = ffxu.mix.inventory()
  local inv_ver = inv and inv.version or 0
  local counts = inv and inv.counts or nil

  local sig = string.format("%s|%s|%s|%d|%d|%d|%s",
    active_tab, tier_filter, tostring(cheats_ok), inv_ver, seen_version, selected_result, tostring(ffxu.store.collapsed))
  if not force and window_open and sig == last_sig then
    return
  end
  last_sig = sig
  window_open = true

  local seen_entries, seen_pair_count = build_seen_entries(counts)
  local seen_ready = 0
  for i = 1, #seen_entries do
    if seen_entries[i].available then seen_ready = seen_ready + 1 end
  end

  local items = {}

  -- Mode tabs: Seen vs Cheat (All Mixes). When cheats are off, the cheat tab stays disabled/greyed.
  items[#items + 1] = {
    "tabs",
    {
      {
        id = "seen",
        label = string.format("Seen (%d)", #seen_entries),
        active = active_tab == "seen",
        color = COLOR_CHIP_OK,
      },
      {
        id = "all",
        label = cheats_ok and "All Mixes (64)" or "All Mixes (Cheat off)",
        active = active_tab == "all",
        disabled = not cheats_ok,
        color = COLOR_GOLD,
      },
    },
    id = "mode-tabs",
    on_click = function(tab_id)
      if tab_id == "all" and not ffxu.cheats.allowed() then return end
      if ffxu.store.tab ~= tab_id then
        ffxu.store.tab = tab_id
        selected_result = 0
        draw(true)
      end
    end,
  }

  local title
  if active_tab == "all" and cheats_ok then
    local cheat_entries, ready_total = build_cheat_entries()
    if not cheat_entries or #cheat_entries == 0 then
      title = "Mix Tracker · All Mixes"
      items[#items + 1] = { "text", "Mix table is not available yet.", size = 13, color = "muted" }
    else
      title = string.format("Mix Tracker · All (%d/%d ready)", ready_total, #cheat_entries)
      local top_cards, cards, result_ids, selected_idx = build_cheat_cards(cheat_entries, tier_filter)

      -- Highlighted "You can make now" callout for top available S/A Mixes
      if #top_cards > 0 then
        items[#items + 1] = {
          "text",
          string.format("You can make now (top S/A — %d):", #top_cards),
          size = 12,
          color = "gold",
          bold = true,
        }
        items[#items + 1] = {
          "cards",
          top_cards,
          id = TOP_CARDS_ID,
          max_height = 136,
        }
        items[#items + 1] = { "space", 4 }
      else
        items[#items + 1] = {
          "text",
          "You can make now: no S or A tier Mix craftable with current items.",
          size = 12,
          color = "muted",
        }
      end

      -- Tier filter strip: All | S | A | B | C | D | E
      local tier_tabs = {
        { id = "ALL", label = "All", active = tier_filter == "ALL", color = COLOR_CHIP_OK },
      }
      for i = 1, #Tiers.ORDER do
        local tr = Tiers.ORDER[i]
        tier_tabs[#tier_tabs + 1] = {
          id = tr,
          label = tr,
          active = tier_filter == tr,
          color = Tiers.color(tr),
        }
      end
      items[#items + 1] = {
        "tabs",
        tier_tabs,
        id = "tier-tabs",
        on_click = function(tr)
          if ffxu.store.tier_filter ~= tr then
            ffxu.store.tier_filter = tr
            selected_result = 0
            draw(true)
          end
        end,
      }

      if #cards > 0 then
        items[#items + 1] = {
          "cards",
          cards,
          id = CARDS_ID,
          max_height = #top_cards > 0 and 180 or DEFAULT_CARDS_HEIGHT,
          selected = selected_idx,
          on_select = function(row_idx)
            local rid = result_ids[row_idx]
            if rid then
              selected_result = (selected_result == rid) and 0 or rid
              draw(true)
            end
          end,
        }
      else
        items[#items + 1] = { "text", "No Mixes in tier " .. tier_filter .. ".", size = 13, color = "muted" }
      end
    end
  else
    -- Seen Mixes view (always available; no cheat required)
    title = #seen_entries > 0
      and string.format("Mix Tracker (%d ready · %d seen)", seen_ready, #seen_entries)
      or "Mix Tracker (0 seen)"

    if #seen_entries == 0 then
      items[#items + 1] = {
        "text",
        "No Mixes seen yet. Use Rikku's Mix in battle to record recipes here.",
        size = 13,
        color = "muted",
      }
    else
      local cards, result_ids, selected_idx = build_seen_cards(seen_entries)
      items[#items + 1] = {
        "cards",
        cards,
        id = CARDS_ID,
        max_height = DEFAULT_CARDS_HEIGHT,
        selected = selected_idx,
        on_select = function(row_idx)
          local rid = result_ids[row_idx]
          if rid then
            selected_result = (selected_result == rid) and 0 or rid
            draw(true)
          end
        end,
      }
      items[#items + 1] = {
        "text",
        string.format("%d distinct recipe pair(s) recorded.", seen_pair_count),
        size = 11,
        color = "muted",
      }
    end

    -- Cheat section: collapsed and greyed while cheats are off; clickable shortcut when cheats are on.
    if not cheats_ok then
      items[#items + 1] = {
        "section",
        "All 64 Mixes by Tier (Cheat)",
        id = "cheat-section",
        collapsed = true,
        disabled = true,
        hint = "Allow cheat mods in Settings › Mods",
      }
    else
      items[#items + 1] = {
        "section",
        "All 64 Mixes by Tier (Cheat)",
        id = "cheat-section",
        collapsed = true,
        disabled = false,
        hint = "Click to open full tiered catalog",
        color = COLOR_GOLD,
        on_toggle = function()
          ffxu.store.tab = "all"
          selected_result = 0
          draw(true)
        end,
      }
    end
  end

  items[#items + 1] = {
    "text",
    "Drag title · Click/O/L2 fold · Wheel/U/J/R-Stick scroll · K toggle",
    size = 11,
    color = "muted",
  }

  local spec = {
    title = title,
    anchor = "top_left",
    area = "safe",
    x = 0,
    y = 8,
    width = DEFAULT_WIDTH,
    max_height = DEFAULT_MAX_HEIGHT,
    show = "battle",
    collapsible = true,
    collapsed = ffxu.store.collapsed == true,
    draggable = true,
    on_move = function(nx, ny)
      ffxu.store.pos = { x = nx, y = ny }
    end,
    items = items,
  }
  if type(ffxu.store.pos) == "table" and type(ffxu.store.pos.x) == "number" and type(ffxu.store.pos.y) == "number" then
    spec.drag_x = ffxu.store.pos.x
    spec.drag_y = ffxu.store.pos.y
  end

  ffxu.ui.window(WINDOW_ID, spec)
end

-- ---- Mix observation -----------------------------------------------------------------------------------------------

ffxu.on("mix_used", function(ev)
  if type(ev) ~= "table" or type(ev.item_a) ~= "number" or type(ev.item_b) ~= "number" or type(ev.result) ~= "number" then
    return
  end
  local a, b = ev.item_a, ev.item_b
  if a > b then a, b = b, a end
  local key = pair_key(a, b)
  local existing = ffxu.store.seen[key]
  if type(existing) == "table" then
    existing.count = (existing.count or 0) + 1
    existing.result = ev.result
    existing.last_seen = ev.game_time or os.time()
  else
    ffxu.store.seen[key] = {
      a = a,
      b = b,
      result = ev.result,
      count = 1,
      first_seen = ev.game_time or os.time(),
      actor = ev.actor or 6,
    }
  end
  seen_version = seen_version + 1
  local res_name = (ev.result_name and ev.result_name ~= "") and ev.result_name or safe_cmd_name(ev.result)
  ffxu.log(string.format("recorded Mix: 0x%04x + 0x%04x -> %s (0x%04x, tier %s)",
    a, b, res_name, ev.result, Tiers.of(ev.result)))
  draw(true)
end)

ffxu.on("mix_changed", function()
  draw(false)
end)

ffxu.on("battle_start", function()
  pinned = false
  draw(false)
end)

ffxu.on("battle_end", function()
  pinned = false
  selected_result = 0
  draw(false)
end)

ffxu.on("map_loaded", function()
  draw(false)
end)

-- ---- Keyboard binds (non-conflicting with FFXU and Rikku's Mix grid) -----------------------------------------------

ffxu.keys.bind("toggle", "K", "Toggle Mix Tracker in battle")
ffxu.keys.bind("scroll_up", "U", "Scroll Mix Tracker up")
ffxu.keys.bind("scroll_down", "J", "Scroll Mix Tracker down")
ffxu.keys.bind("collapse", "O", "Collapse Mix Tracker")
ffxu.keys.bind("switch_tab", "I", "Switch Mix Tracker view")

ffxu.on("key", function(name)
  if not ffxu.state.battle then return end
  if name == "toggle" then
    if ffxu.state.mix_menu then
      ffxu.store.collapsed = not ffxu.store.collapsed
    else
      pinned = not pinned
    end
    draw(true)
  elseif name == "collapse" and window_open then
    ffxu.store.collapsed = not ffxu.store.collapsed
    draw(true)
  elseif name == "scroll_up" and window_open then
    ffxu.ui.scroll(WINDOW_ID, CARDS_ID, -120)
  elseif name == "scroll_down" and window_open then
    ffxu.ui.scroll(WINDOW_ID, CARDS_ID, 120)
  elseif name == "switch_tab" and window_open then
    if ffxu.cheats.allowed() then
      ffxu.store.tab = (ffxu.store.tab == "all") and "seen" or "all"
      selected_result = 0
      draw(true)
    else
      ffxu.ui.toast("Mix Tracker: cheats are off")
    end
  end
end)

-- ---- Esc › Mods menu & Settings › Mods -----------------------------------------------------------------------------

ffxu.menu.section("mix-tracker", "Mix Tracker", {
  collapsed = false,
  description = "Toggle or manage Rikku's Mix Tracker battle window.",
})

ffxu.menu.action("toggle-window", "Show / Hide Mix Tracker (in battle)", function()
  if not ffxu.state.battle then
    ffxu.ui.toast("Mix Tracker: opens in battle")
    return
  end
  pinned = not pinned
  draw(true)
end, {
  section = "mix-tracker",
  description = "Toggle the Mix Tracker window during the current battle.",
})

ffxu.menu.action("reset-pos", "Reset window position", function()
  ffxu.store.pos = nil
  ffxu.store.collapsed = false
  draw(true)
  ffxu.ui.toast("Mix Tracker: position reset")
end, {
  section = "mix-tracker",
  description = "Return the Mix Tracker window to its default top-left position.",
})

ffxu.ui.settings({
  {
    key = "open_on_cheat_tab",
    kind = "bool",
    label = "Default to All Mixes (Cheat)",
    description = "Open on the full tiered Mix catalog when Allow cheat mods is enabled.",
    default = false,
    on_change = function(_, val)
      if val == true and ffxu.cheats.allowed() then
        ffxu.store.tab = "all"
      else
        ffxu.store.tab = "seen"
      end
      draw(true)
    end,
  },
})

draw(false)

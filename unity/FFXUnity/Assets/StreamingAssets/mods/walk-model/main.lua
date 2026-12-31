-- Walking model (lane B483): who the field leader is drawn as. One Settings › Mods row picks the member (and outfit);
-- ffxu.field.set_leader_model does the rest. An Esc › Mods line says what is shown now and why.

-- the row's choices: { value, label, member, outfit }; "story" is the game's own leader
local CHOICES = {
  { "story", "Story (Tidus)", nil, nil },
  { "yuna", "Yuna", "yuna", nil },
  { "yuna-wedding", "Yuna: wedding dress", "yuna", "wedding" },
  { "yuna-x2-gunner", "Yuna: FFX-2 Gunner", "yuna", "x2-gunner" },
  { "auron", "Auron", "auron", nil },
  { "wakka", "Wakka", "wakka", nil },
  { "lulu", "Lulu", "lulu", nil },
  { "kimahri", "Kimahri", "kimahri", nil },
  { "rikku", "Rikku", "rikku", nil },
  { "rikku-x2-thief", "Rikku: FFX-2 Thief", "rikku", "x2-thief" },
  { "seymour", "Seymour", "seymour", nil },
  { "jecht", "Jecht", "jecht", nil },
  { "braska", "Braska", "braska", nil },
  { "yunalesca", "Yunalesca", "yunalesca", nil },
  { "cid", "Cid", "cid", nil },
  { "kinoc", "Maester Kinoc", "kinoc", nil },
  { "botta", "Botta", "botta", nil },
}

local ACTION = "walk-model"
local WHY = {
  off = "the story's leader",
  shown = "walking",
  loading = "loading",
  story = "the story's leader for now (a cutscene, or a leader who is not Tidus)",
  battle = "battle shows the game's own party",
  minigame = "a mini-game shows the game's own leader (a chocobo race, the Jecht Shot)",
  ["no-rig"] = "this model has no rig map: rebuild the rig maps",
}

local function find(value)
  for _, c in ipairs(CHOICES) do
    if c[1] == value then return c end
  end
  return CHOICES[1]
end

local line = ""
local function status()
  local m = ffxu.field.leader_model()
  local pick = find(ffxu.settings.walker)
  local text = "Walking as: " .. pick[2]
  -- another mod draws the leader for now (API 71): our choice is kept, and comes back by itself
  if m.override then text = text .. " (" .. m.override.owner_name .. " chooses for now)"
  elseif m.status ~= "off" and m.status ~= "shown" then text = text .. " (" .. (WHY[m.status] or m.status) .. ")" end
  if text ~= line then
    local label = pick[2]
    -- the toast says only who; the line itself keeps the reason (a toast row is short)
    ffxu.menu.action(ACTION, text, function() ffxu.ui.toast("Walking as: " .. label) end,
      "Settings › Mods › Walking model chooses who you walk as. Cutscenes and battles show the story's own party.")
    line = text
  end
end

local function apply()
  local pick = find(ffxu.settings.walker)
  local ok, why = ffxu.field.set_leader_model(pick[3], pick[4])
  if not ok then ffxu.log(why) end
  status()
end

local values, labels = {}, {}
for i, c in ipairs(CHOICES) do
  values[i] = c[1]
  labels[i] = c[2]
end

ffxu.ui.settings({
  {
    key = "walker",
    label = "Walk as",
    description = "Drawn on the field leader while you have control. The FFX-2 outfits need FFX2_Data.vbf.",
    kind = "choice",
    choices = values,
    labels = labels,
    default = "yuna",
    on_change = function() apply() end,
  },
})

ffxu.on("leader_changed", function() status() end)
apply()

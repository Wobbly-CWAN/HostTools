local report = use("httest.report", 1)
local info = use("hosttools.info", 1)
local emotes = use("hosttools.emotes", 1)

-- "key=a|b": the first two values a call returns.
local function say(key, a, b) report.say(key .. "=" .. tostring(a) .. "|" .. tostring(b)) end

local tasks = {}

function tasks.read()
  say("version", info.version())
  say("active", info.active())
  say("max_players", info.max_players())
  say("player_count", info.player_count())
  say("ban_count", info.ban_count())
  say("cheats_allowed", info.cheats_allowed())
  for _, p in ipairs(players.all()) do
    local id = tostring(p.id)
    say("is_staff " .. id, info.is_staff(p))
    say("on_host_pc " .. id, info.on_host_pc(p))
    say("is_guest " .. id, info.is_guest(p))
    say("pc " .. id, info.pc(p))
    say("platform " .. id, info.platform(p))
    say("is_banned " .. id, info.is_banned(p))
    say("leaving " .. id, info.leaving(p))
    -- The list's entries have to arrive as player handles: ask each for its id and pass it back to a call.
    local list = info.same_pc(p)
    local ids = {}
    for i, q in ipairs(list) do ids[i] = tostring(q.id) .. ":" .. tostring((info.on_host_pc(q))) end
    say("same_pc " .. id, #list, table.concat(ids, ";"))
  end
end

function tasks.keys()
  local keys, why = emotes.keys()
  if keys then say("keys", #keys, table.concat(keys, "\t")) else say("keys", keys, why) end
  say("thumbs_up", emotes.thumbs_up())
  say("thumbs_down", emotes.thumbs_down())
end

function tasks.names()
  for name in pairs(info) do report.say("fn hosttools.info." .. name) end
  for name in pairs(emotes) do report.say("fn hosttools.emotes." .. name) end
  -- Events can't be listed from a script: each listed one must be taken, and an unknown one refused.
  local function none() end
  for _, name in ipairs({ "hosttools.info.kicked", "hosttools.info.banned", "hosttools.emotes.played" }) do
    local ok, token = pcall(events.on, name, none)
    say("event " .. name, ok)
    if ok then events.off(token) end
  end
  say("event nosuch", (pcall(events.on, "hosttools.info.nosuch", none)))
end

addons.register{ id = "main", start = function()
  events.on("hosttools.emotes.played", function(p, key) report.say("played=" .. tostring(p.id) .. "|" .. tostring(key)) end)
  local function action(name)
    events.on("hosttools.info." .. name, function(t)
      report.say(name .. "=" .. tostring(t.name) .. "|" .. tostring(t.by) .. "|" .. tostring(t.reason)
        .. "|" .. tostring(t.scope) .. "|" .. tostring(t.pc))
    end)
  end
  action("kicked")
  action("banned")
  timer.every(0.25, function()
    local t = report.task()
    if not t or not tasks[t] then return end
    local ok, err = pcall(tasks[t])
    if not ok then report.say("error=" .. tostring(err)) end
    report.say("done=" .. t)
  end)
end }

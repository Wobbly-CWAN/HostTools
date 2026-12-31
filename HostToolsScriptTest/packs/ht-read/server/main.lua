local report = use("httest.report")
local hosttools = use("hosttools")

-- "key=a|b": the first two values.
local function say(key, a, b) report.say(key .. "=" .. tostring(a) .. "|" .. tostring(b)) end

local tasks = {}

function tasks.read()
  say("active", hosttools.is_active)
  say("max_players", hosttools.max_players)
  for _, p in ipairs(players.all()) do
    local id = tostring(p.id)
    say("is_staff " .. id, hosttools.is_staff(p))
    say("is_guest " .. id, hosttools.is_guest(p))
    say("pc " .. id, hosttools.pc(p))
    say("platform " .. id, hosttools.platform(p))
    -- The list's entries have to arrive as player handles: ask each for its id and pass it back to a call.
    local list = hosttools.same_pc(p)
    local ids = {}
    for i, q in ipairs(list) do ids[i] = tostring(q.id) .. ":" .. tostring((hosttools.is_staff(q))) end
    say("same_pc " .. id, #list, table.concat(ids, ";"))
  end
end

function tasks.thumbs()
  say("thumbs_up", hosttools.thumbs_up)
  say("thumbs_down", hosttools.thumbs_down)
end

-- A module can't be listed from a script, so the test names what to look up: "names a b c".
function tasks.names(list)
  for name in string.gmatch(list, "%S+") do
    local ok, value = pcall(function() return hosttools[name] end)
    say("name " .. name, ok, ok and type(value))
  end
end

hosttools.emoted:connect(function(p, emote) report.say("played=" .. tostring(p.id) .. "|" .. tostring(emote)) end)

local function action(name)
  hosttools[name]:connect(function(t)
    report.say(name .. "=" .. tostring(t.name) .. "|" .. tostring(t.by) .. "|" .. tostring(t.reason)
      .. "|" .. tostring(t.scope) .. "|" .. tostring(t.pc))
  end)
end
action("kicked")
action("banned")

task.every(0.25, function()
  local t = report.task()
  if not t then return end
  -- "name", or "name words".
  local name, rest = string.match(t, "^(%S+)%s*(.*)$")
  if not tasks[name] then return end
  local ok, err = pcall(tasks[name], rest)
  if not ok then report.say("error=" .. tostring(err)) end
  report.say("done=" .. t)
end)

local report = use("httest.report", 1)
local kick = use("hosttools.kick", 1)

local function say(key, a, b, c) report.say(key .. "=" .. tostring(a) .. "|" .. tostring(b) .. "|" .. tostring(c)) end

-- The two-PC run's messages: HostToolsScriptClient/Shared.cs has the same two.
local guest_message = "HT test: your guest has to leave"
local pc_message = "HT test: you have to leave"

local function who(id)
  for _, p in ipairs(players.all()) do
    if tostring(p.id) == id then return p end
  end
end

local tasks = {}

-- T1: only the host's own players are here, so every kick here must be refused. Anybody else who got in is left alone.
function tasks.refuse()
  local p
  for _, q in ipairs(players.all()) do
    if q.is_local then
      p = p or q
      local id = tostring(q.id)
      say("can " .. id, kick.can(q, "pc"))
      say("kick " .. id, kick.kick(q, { reason = "t1 refusal", message = "t1 refusal" }))
    end
  end
  say("long_reason", pcall(kick.kick, p, { reason = string.rep("x", 201) }))
  say("long_message", pcall(kick.kick, p, { message = string.rep("x", 201) }))
  say("bad_scope", pcall(kick.kick, p, { scope = "all" }))
  say("bad_text", pcall(kick.kick, p, { reason = 5 }))
  say("colon", pcall(function() return kick:can(p) end))
end

function tasks.probe()
  say("probe", pcall(kick.can, players.all()[1]))
end

-- T2: the joined PC's guest alone, then at once its first player, which the rate has to refuse.
function tasks.rate(guest, first)
  local g, f = who(guest), who(first)
  if not g then report.say("placement=no player " .. guest) return end
  if not f then report.say("placement=no player " .. first) return end
  local t = report.ms()
  local a, b = kick.kick(g, { scope = "player", reason = "t2 guest kick", message = guest_message })
  report.num("kick_ms rate", report.ms() - t)
  say("guest", a, b)
  say("rate", kick.kick(f, { reason = "t2 pc kick", message = pc_message }))
end

function tasks.message(first)
  local f = who(first)
  if not f then report.say("placement=no player " .. first) return end
  local t = report.ms()
  local a, b = kick.kick(f, { reason = "t2 pc kick", message = pc_message })
  report.num("kick_ms message", report.ms() - t)
  say("message", a, b)
end

function tasks.silent(first)
  local f = who(first)
  if not f then report.say("placement=no player " .. first) return end
  local t = report.ms()
  local a, b = kick.kick(f, { reason = "t2 silent kick" })
  report.num("kick_ms silent", report.ms() - t)
  say("silent", a, b)
end

-- The module's names as the game has them, against ScriptSurface.
function tasks.names()
  for name in pairs(kick) do report.say("fn hosttools.kick." .. name) end
end

addons.register{ id = "main", start = function()
  timer.every(0.25, function()
    local t = report.task()
    if not t then return end
    -- "name", or "name id", or "name id id".
    local name, a, b = string.match(t, "^(%S+)%s*(%S*)%s*(%S*)$")
    if not tasks[name] then return end
    local ok, err = pcall(tasks[name], a, b)
    if not ok then report.say("error=" .. tostring(err)) end
    report.say("done=" .. t)
  end)
end }

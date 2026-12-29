local report = use("httest.report", 1)
local kick = use("hosttools.kick", 1)

local function say(key, a, b, c) report.say(key .. "=" .. tostring(a) .. "|" .. tostring(b) .. "|" .. tostring(c)) end

local tasks = {}

-- Only ever the host's own players: every kick here must be refused.
function tasks.refuse()
  for _, p in ipairs(players.all()) do
    local id = tostring(p.id)
    say("can " .. id, kick.can(p, "pc"))
    say("kick " .. id, kick.kick(p, { reason = "t1 refusal", message = "t1 refusal" }))
  end
  local p = players.all()[1]
  say("long_reason", pcall(kick.kick, p, { reason = string.rep("x", 201) }))
  say("long_message", pcall(kick.kick, p, { message = string.rep("x", 201) }))
  say("bad_scope", pcall(kick.kick, p, { scope = "all" }))
  say("bad_text", pcall(kick.kick, p, { reason = 5 }))
  say("colon", pcall(function() return kick:can(p) end))
end

function tasks.probe()
  say("probe", pcall(kick.can, players.all()[1]))
end

addons.register{ id = "main", start = function()
  timer.every(0.25, function()
    local t = report.task()
    if not t or not tasks[t] then return end
    local ok, err = pcall(tasks[t])
    if not ok then report.say("error=" .. tostring(err)) end
    report.say("done=" .. t)
  end)
end }

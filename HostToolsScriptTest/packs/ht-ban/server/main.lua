local report = use("httest.report", 1)
local ban = use("hosttools.ban", 1)

local function say(key, a, b, c) report.say(key .. "=" .. tostring(a) .. "|" .. tostring(b) .. "|" .. tostring(c)) end

local tasks = {}

-- T1: only the host's own players are here, so every ban must be refused. Anybody else who got in is left alone.
function tasks.refuse()
  for _, p in ipairs(players.all()) do
    if p.is_local then
      local id = tostring(p.id)
      say("can " .. id, ban.can(p))
      say("ban " .. id, ban.ban(p, { reason = "t1 refusal", message = "t1 refusal" }))
    end
  end
end

-- T2: bans the first joined player.
function tasks.ban()
  for _, p in ipairs(players.all()) do
    if not p.is_local then
      local t = report.ms()
      local ok, a, b = pcall(ban.ban, p, { reason = "t2 ban" })
      report.num("kick_ms ban", report.ms() - t)
      say("ban", ok, a, b)
      break
    end
  end
end

function tasks.names()
  for name in pairs(ban) do report.say("fn hosttools.ban." .. name) end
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

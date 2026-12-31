local report = use("httest.report")
local hosttools = use("hosttools")

local function say(key, a, b) report.say(key .. "=" .. tostring(a) .. "|" .. tostring(b)) end

task.every(0.25, function()
  if report.task() ~= "refused" then return end
  local p = players.all()[1]
  say("kick", hosttools.kick(p))
  say("can_kick", hosttools.can_kick(p))
  say("ban", hosttools.ban(p))
  say("can_ban", hosttools.can_ban(p))
  report.say("done=refused")
end)

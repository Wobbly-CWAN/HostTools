local report = use("httest.report", 1)
local kick = use("hosttools.kick", 1)

-- "cmd htkick <name>": the host's own command passes the permission check and meets the rule about the host's PC.
commands.register{ name = "htkick", help = "Host Tools test", run = function(player, args)
  local p, why = players.find(args[1] or "")
  if not p then report.say("cmd=no player|" .. tostring(why)) return end
  local ok, a, b = pcall(kick.kick, p, { reason = "t1 command" })
  report.say("cmd=" .. tostring(ok) .. "|" .. tostring(a) .. "|" .. tostring(b))
end }

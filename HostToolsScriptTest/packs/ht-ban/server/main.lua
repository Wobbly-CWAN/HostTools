-- For the two-PC run (T2): bans the first joined player when told to.
local report = use("httest.report", 1)
local ban = use("hosttools.ban", 1)

addons.register{ id = "main", start = function()
  timer.every(0.25, function()
    if report.task() ~= "ban" then return end
    for _, p in ipairs(players.all()) do
      if not p.is_local then
        local ok, a, b = pcall(ban.ban, p, { reason = "t2 ban" })
        report.say("ban=" .. tostring(ok) .. "|" .. tostring(a) .. "|" .. tostring(b))
        break
      end
    end
    report.say("done=ban")
  end)
end }

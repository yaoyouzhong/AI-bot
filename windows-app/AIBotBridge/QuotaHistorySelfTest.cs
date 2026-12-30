namespace AIBotBridge;

internal static class QuotaHistorySelfTest
{
    internal static void VerifyReplayedWindow()
    {
        var at = new DateTimeOffset(2026, 12, 29, 7, 24, 0, TimeSpan.FromHours(8));
        var old = new QuotaObservation(at, "PRO", 32, at.AddDays(6), null, null, "fixture");
        var zero = old with { At = at.AddMinutes(2), Weekly = 0, WeeklyReset = at.AddDays(7) };
        var late = old with { At = at.AddMinutes(6) };
        var rows = new[] { old, zero, zero with { At = at.AddMinutes(4), WeeklyReset = at.AddDays(7).AddMinutes(2) },
            late, zero with { At = at.AddMinutes(8) }, zero with { At = at.AddMinutes(10), Weekly = 73 } };
        var day = QuotaHistory.Daily(rows, new(2026,12,29), 1, QuotaHistory.StatisticsZone)[0];
        if (day is not { Growth: 73, Resets: 1, Partial: true, WindowChanges: 1 } ||
            Tab5QuotaTrend.Build(rows, at.AddDays(1)).Days[^2].Used != 73)
            throw new InvalidOperationException("Old quota window rebound was counted twice.");
        rows[3] = late with { WeeklyReset = zero.WeeklyReset };
        if (QuotaHistory.Daily(rows[..4], new(2026,12,29), 1, QuotaHistory.StatisticsZone)[0].Growth != 32)
            throw new InvalidOperationException("Genuine consumption in the new window was suppressed.");
    }

    internal static void Run()
    {
        VerifyReplayedWindow();
        var folder = Path.Combine(Environment.CurrentDirectory, "artifacts", "quota-history-test-" + Guid.NewGuid().ToString("N"));
        var history = new QuotaHistory(folder);
        var at = new DateTimeOffset(2026, 9, 10, 10, 0, 0, TimeSpan.Zero);
        var reset = at.AddDays(1);
        ProviderQuotaSnapshot Q(DateTimeOffset time, double value, DateTimeOffset? expiry = null, bool stale = false, string plan = "PRO") =>
            new("codex", plan, 30, time.AddHours(5), value, expiry ?? reset, null, [], time, stale);
        void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
        history.Record(Q(at, 20)); history.Record(Q(at.AddMinutes(2), 28)); history.Record(Q(at.AddMinutes(2), 35));
        history.Record(Q(at.AddMinutes(3), 90, stale: true));
        var day = QuotaHistory.Daily(history.Read(), new(2026,9,10), 7, TimeZoneInfo.Utc)[^1];
        Require(day.Growth == 8 && day.Samples == 2 && day.Partial, "Growth/duplicate/stale/baseline failed.");
        Require(QuotaHistory.Daily(history.Read(), new(2026,9,10), 7, TimeZoneInfo.Utc)[0].Growth is null, "Missing day became zero.");
        var restart = new QuotaHistory(folder); Require(restart.Read().Length == 2, $"History persistence failed: save={history.PersistenceDiagnostic ?? "none"}; load={restart.Error ?? "none"}.");
        restart.Record(Q(at.AddMinutes(20), 60)); restart.Record(Q(at.AddMinutes(22), 62));
        Require(QuotaHistory.Daily(restart.Read(), new(2026,9,10), 1, TimeZoneInfo.Utc)[0].Growth == 10, "Offline gap counted as exact daily growth.");
        var verifiedGap = QuotaHistory.Daily(restart.Read().Select(x => x with { AccountFingerprint = "same-account" }).ToArray(),
            new(2026,9,10), 1, TimeZoneInfo.Utc)[0];
        Require(verifiedGap.Growth == 42 && verifiedGap.Partial && verifiedGap.Gaps == 1,
            "Same-account same-window cumulative use lost across a pause.");
        var delayedPoll = QuotaHistory.Daily([
            new(at,"PRO",25,reset,null,null,"same-account"),
            new(at.AddSeconds(309),"PRO",26,reset,null,null,"same-account")],new(2026,9,10),1,TimeZoneInfo.Utc)[0];
        Require(delayedPoll.Growth == 1 && delayedPoll.Partial, "Five-minute polling jitter discarded observable use.");
        restart.Record(Q(at.AddMinutes(24), 5)); restart.Record(Q(at.AddMinutes(26), 7));
        Require(QuotaHistory.Daily(restart.Read(), new(2026,9,10), 1, TimeZoneInfo.Utc)[0].Growth == 12, "Decline/new baseline failed.");
        var before = new QuotaObservation(at, "PRO", 95, at.AddMinutes(1), 0, null);
        var after = new QuotaObservation(at.AddMinutes(2), "PRO", 3, at.AddDays(7), 3, null);
        var resetDay = QuotaHistory.Daily([before, after], new(2026,9,10), 1, TimeZoneInfo.Utc)[0];
        Require(resetDay.Growth == 3 && resetDay.Resets == 1, "Reset segmentation failed.");
        Require(resetDay.Partial, "Missing midnight boundaries marked complete.");
        var jitter = QuotaHistory.Daily([
            before with { Weekly = 20, WeeklyReset = at.AddDays(7) },
            after with { Weekly = 23, WeeklyReset = at.AddDays(7).AddSeconds(1) }
        ], new(2026,9,10), 1, TimeZoneInfo.Utc)[0];
        Require(jitter.Growth == 3 && jitter.UncertainResets == 0 && jitter.Resets == 0, "Reset timestamp jitter discarded valid use.");
        foreach (var seconds in new[] { -60, -3, 3, 60 })
        foreach (var usage in new[] { 68.0, 70.0, 5.0 })
        {
            var baseline = before with { Weekly = 68, WeeklyReset = at.AddDays(7) };
            var sample = after with { Weekly = usage, WeeklyReset = baseline.WeeklyReset!.Value.AddSeconds(seconds) };
            var observed = QuotaHistory.Daily([baseline, sample], new(2026,9,10), 1, TimeZoneInfo.Utc)[0];
            Require(observed.Resets == 0 && observed.UncertainResets == (usage < 68 ? 1 : 0) &&
                observed.Growth == (usage < 68 ? (double?)null : usage - 68), "Jitter tolerance hid a decline or discarded stable/increasing usage.");
        }
        var roundTrip = QuotaHistory.Daily([
            before with { Weekly = 68, WeeklyReset = at.AddDays(7) },
            after with { Weekly = 68, WeeklyReset = at.AddDays(7).AddSeconds(3) },
            after with { At = at.AddMinutes(4), Weekly = 68, WeeklyReset = at.AddDays(7) }
        ], new(2026,9,10), 1, TimeZoneInfo.Utc)[0];
        Require(roundTrip.Growth == 0 && roundTrip.UncertainResets == 0 && roundTrip.Resets == 0, "Today's three-second roundtrip counted as resets.");
        var shifted = QuotaHistory.Daily([
            before with { Weekly = 68, WeeklyReset = at.AddDays(7) },
            after with { Weekly = 70, WeeklyReset = at.AddDays(7).AddSeconds(61) }
        ], new(2026,9,10), 1, TimeZoneInfo.Utc)[0];
        Require(shifted.Growth is null && shifted.UncertainResets == 1, "Substantial deadline change silently counted.");
        var offlineReset = QuotaHistory.Daily([before, after with { At = at.AddMinutes(20) }], new(2026,9,10), 1, TimeZoneInfo.Utc)[0];
        Require(offlineReset.Gaps == 1 && offlineReset.Resets == 0 && offlineReset.UncertainResets == 0 && offlineReset.Growth is null, "Offline gap reported as an observed reset.");
        var manual = after with { At=at.AddMinutes(2), WeeklyReset=before.WeeklyReset };
        var uncertain = QuotaHistory.Daily([before,manual],new(2026,9,10),1,TimeZoneInfo.Utc)[0];
        Require(uncertain.UncertainResets==1 && uncertain.Growth is null && uncertain.Partial, "Unconfirmed reset fabricated consumption.");
        var start = new DateTimeOffset(2026,9,8,0,0,0,TimeSpan.Zero);
        var complete = Enumerable.Range(0,721).Select(i=>new QuotaObservation(start.AddMinutes(i*2),"PRO",20+Math.Min(i,719)/71.9,start.AddDays(7),null,null,"test-account")).ToArray();
        var full = QuotaHistory.Daily(complete,new(2026,9,10),3,TimeZoneInfo.Utc);
        Require(full[0].Growth==10 && !full[0].Partial && full[1].Growth==0,"Midnight sample assigned to wrong day or counted twice.");
        Require(QuotaHistory.AverageRecorded(full,new(2026,9,10))==(10.0,1),"Missing dates entered daily average.");
        var paused = complete.Where((_,i)=>i<240||i>360).ToArray();
        var recoveredDay = QuotaHistory.Daily(paused,new(2026,9,10),3,TimeZoneInfo.Utc)[0];
        Require(recoveredDay.Growth==10 && !recoveredDay.Partial && recoveredDay.Gaps==1,
            "Same-day cumulative readings failed to recover a polling pause with covered midnight boundaries.");
        var unknownPause = paused.Select((x,i)=>i==239?x with {AccountFingerprint=null}:x).ToArray();
        Require(QuotaHistory.Daily(unknownPause,new(2026,9,10),3,TimeZoneInfo.Utc)[0].Partial,
            "A pause with unknown account identity was treated as complete.");
        var resetDuringPause = paused.Select((x,i)=>i>=240?x with {Weekly=1}:x).ToArray();
        Require(QuotaHistory.Daily(resetDuringPause,new(2026,9,10),3,TimeZoneInfo.Utc)[0].Partial,
            "An unverified decrease during a polling pause was treated as complete.");
        QuotaObservation SampleAt(int minutes,double used)=>new(start.AddMinutes(minutes),"PRO",used,start.AddDays(7),null,null,"test-account");
        // Two closed Beijing days around a delayed poll, plus the current day.
        var beijingMidnight = new DateTimeOffset(2026, 12, 2, 0, 0, 0, TimeSpan.FromHours(8));
        QuotaObservation Reading(DateTimeOffset time, double weekly) =>
            new(time, "PRO", weekly, beijingMidnight.AddDays(4), null, null, "same-account");
        var left = Reading(beijingMidnight.AddMinutes(-8).AddSeconds(27), 93);
        var right = Reading(beijingMidnight.AddMinutes(1).AddSeconds(19), 95);
        var rowsAroundMidnight = new[] { Reading(beijingMidnight.AddDays(-1), 18), left, right, Reading(beijingMidnight.AddDays(1), 95) };
        var trend = Tab5QuotaTrend.Build(rowsAroundMidnight, beijingMidnight.AddDays(1).AddHours(12));
        Require(trend.Days[^3] is { Used: 75, Partial: false } && trend.Days[^2] is { Used: 2, Partial: false, CarryOver: 0 }
            && trend.Days[^1].Partial, "Short midnight interruption changed the totals or TAB5 coverage flags.");
        foreach (var extraSeconds in new[] { 0, 1 })
        {
            var readings = (QuotaObservation[])rowsAroundMidnight.Clone();
            readings[2] = right with { At = left.At.AddMinutes(10).AddSeconds(extraSeconds) };
            var days = QuotaHistory.Daily(readings, new(2026,12,3), 3, QuotaHistory.StatisticsZone);
            bool longGap = extraSeconds > 0;
            Require(days[0].Partial == longGap && days[1].Partial == longGap && days[1].Gaps == 1 &&
                days[1].CarryOver == (longGap ? 2 : 0) && days[0].Growth == 75 && days[1].Growth == 2,
                "Midnight tolerance hid a polling gap, double counted usage or accepted a long interruption.");
        }
        foreach (var unverifiableReading in new[] { right with { AccountFingerprint = "other" }, right with { Plan = "PLUS" },
            right with { Weekly = 2 }, right with { WeeklyReset = beijingMidnight.AddDays(5) }, right with { Weekly = null } })
        {
            var readings = new[] { rowsAroundMidnight[0], left, unverifiableReading, rowsAroundMidnight[3] };
            var days = QuotaHistory.Daily(readings, new(2026,12,3), 3, QuotaHistory.StatisticsZone);
            Require(days[0].Partial && days[1].Partial, "Unverified midnight interval became a complete day.");
        }
        var overnight = new[]{SampleAt(-60,20),SampleAt(60,20),SampleAt(1380,30),SampleAt(1500,30)};
        var overnightDay=QuotaHistory.Daily(overnight,new(2026,9,10),3,TimeZoneInfo.Utc)[0];
        Require(overnightDay.Growth==10&&!overnightDay.Partial,
            "Unchanged cumulative readings across midnight created a false missing-day boundary.");
        var ambiguousNight=overnight.Select((x,i)=>i==0?x with{Weekly=19}:x).ToArray();
        var ambiguousDay=QuotaHistory.Daily(ambiguousNight,new(2026,9,10),3,TimeZoneInfo.Utc)[0];
        Require(ambiguousDay.Growth==11&&ambiguousDay.CarryOver==1&&ambiguousDay.Partial,"Cross-day cumulative delta was lost or not labelled.");
        var noReadings=QuotaHistory.Daily(new[]{SampleAt(-60,20),SampleAt(1500,20)},new(2026,9,10),3,TimeZoneInfo.Utc)[0];
        Require(noReadings.Growth is null&&noReadings.Partial,"An entirely unobserved day became a complete zero.");
        var segmented = new[]{SampleAt(0,60),SampleAt(60,77),SampleAt(62,3) with {WeeklyReset=start.AddDays(8)},
            SampleAt(1439,28) with {WeeklyReset=start.AddDays(8)},SampleAt(1440,28) with {WeeklyReset=start.AddDays(8)}};
        var segmentedDay=QuotaHistory.Daily(segmented,new(2026,9,10),3,TimeZoneInfo.Utc)[0];
        Require(segmentedDay.Growth==45&&segmentedDay.Resets==1&&!segmentedDay.Partial&&segmentedDay.UncertainResets==0,
            "Normal manual reset lost the new segment's first use or made a covered day incomplete.");
        var scheduled = segmented.Select((x,i)=>i<2?x with {WeeklyReset=start.AddMinutes(61)}:x).ToArray();
        var scheduledDay=QuotaHistory.Daily(scheduled,new(2026,9,10),3,TimeZoneInfo.Utc)[0];
        Require(scheduledDay.Growth==45&&scheduledDay.Resets==1&&!scheduledDay.Partial,
            "Scheduled reset was not accumulated as a normal new segment.");
        var multiple = segmented.Take(3).Concat(new[]{SampleAt(120,28) with {WeeklyReset=start.AddDays(8)},
            SampleAt(122,2) with {WeeklyReset=start.AddDays(9)},SampleAt(1439,7) with {WeeklyReset=start.AddDays(9)},
            SampleAt(1440,7) with {WeeklyReset=start.AddDays(9)}}).ToArray();
        var multipleDay=QuotaHistory.Daily(multiple,new(2026,9,10),3,TimeZoneInfo.Utc)[0];
        Require(multipleDay.Growth==52&&multipleDay.Resets==2&&!multipleDay.Partial,"Multiple reset segments were not summed.");
        Require(QuotaHistory.Daily(complete.Skip(1).ToArray(),new(2026,9,10),3,TimeZoneInfo.Utc)[0].Partial,"Missing midnight baseline accepted.");
        Require(QuotaHistory.Daily(complete.Take(720).ToArray(),new(2026,9,10),3,TimeZoneInfo.Utc)[0].Partial,"Missing closing midnight accepted.");
        var jittered = Enumerable.Range(-1, 723).Select(i => new QuotaObservation(start.AddMinutes(i*2).AddSeconds(7),
            "PRO",20+Math.Clamp(i,0,719)/71.9,start.AddDays(7),null,null,"test-account")).ToArray();
        var jitteredDay = QuotaHistory.Daily(jittered,new(2026,9,10),3,TimeZoneInfo.Utc)[0];
        Require(jitteredDay.Growth == 10 && !jitteredDay.Partial, "Flat midnight boundaries with normal polling jitter never become complete.");
        var midnightIncrease = jittered.Select((x,i) => i==0 ? x with {Weekly=19} : x).ToArray();
        var crossingDay=QuotaHistory.Daily(midnightIncrease,new(2026,9,10),3,TimeZoneInfo.Utc)[0];
        Require(!crossingDay.Partial && crossingDay.Growth==11,
            "Short cross-midnight increment not assigned once to the later sample's date.");
        var switched=complete.Select((x,i)=>i>360?x with{AccountFingerprint="another-account"}:x).ToArray();
        Require(QuotaHistory.Daily(switched,new(2026,9,10),3,TimeZoneInfo.Utc)[0].Partial,"Account switch treated as complete use.");
        Require(QuotaHistory.Daily([before, after with {Plan="PLUS"}], new(2026,9,10), 1, TimeZoneInfo.Utc)[0].Growth is null, "Plan change compared.");
        var midnight = at.Date.AddDays(1);
        Require(QuotaHistory.Daily([before with {At=new DateTimeOffset(midnight.AddMinutes(-1), TimeSpan.Zero)}, after with {At=new DateTimeOffset(midnight.AddMinutes(1), TimeSpan.Zero)}], new(2026,9,11), 1, TimeZoneInfo.Utc)[0].Growth is null, "Cross-day usage falsely assigned.");
        var broken = Path.Combine(folder,"broken"); Directory.CreateDirectory(broken); var path=Path.Combine(broken,"codex-quota-history.json");File.WriteAllText(path,"[null]");
        var damaged = new QuotaHistory(broken); damaged.Record(Q(at,20)); Require(damaged.Error is not null && File.ReadAllText(path)=="[null]", "Damaged evidence overwritten.");
        var retryFolder = Path.Combine(folder, "retry");
        var retry = new QuotaHistory(retryFolder);
        var blockedTemporary = Path.Combine(retryFolder, "codex-quota-history.json.tmp");
        Directory.CreateDirectory(blockedTemporary);
        retry.Record(Q(at, 20));
        Require(retry.Error is not null, "Save failure not surfaced.");
        Directory.Delete(blockedTemporary);
        retry.Record(Q(at.AddMinutes(2), 22));
        Require(retry.Error is null && new QuotaHistory(retryFolder).Read().Length == 2, "Transient save failure permanently stopped history persistence.");
        var journalFolder = Path.Combine(folder, "journal"); Directory.CreateDirectory(journalFolder);
        var snapshotPath = Path.Combine(journalFolder, "codex-quota-history.json");
        var journalPath = Path.ChangeExtension(snapshotPath, ".jsonl");
        string originalSnapshot = System.Text.Json.JsonSerializer.Serialize(new[] { before });
        File.WriteAllText(snapshotPath, originalSnapshot);
        var incremental = new QuotaHistory(journalFolder);
        incremental.Record(Q(at.AddMinutes(1), 22));
        Require(File.ReadAllText(snapshotPath) == originalSnapshot && new FileInfo(journalPath).Length < 1024,
            "One observation rewrote the snapshot or did not append a small delta.");
        File.AppendAllText(journalPath, """{"At":"torn write""");
        incremental = new QuotaHistory(journalFolder);
        Require(incremental.Error is null && incremental.Read().Length == 2, "Torn journal tail hid valid observations.");
        incremental.Record(Q(at.AddMinutes(2), 23));
        Require(new QuotaHistory(journalFolder).Read().Length == 3, "Appending did not recover a torn tail.");
        var syntheticRows = Enumerable.Range(3, 1500).Select(i => System.Text.Json.JsonSerializer.Serialize(
            before with { At = at.AddMinutes(i), AccountFingerprint = new string('a', 64) }));
        File.AppendAllLines(journalPath, syntheticRows);
        incremental = new QuotaHistory(journalFolder);
        string oldJournal = File.ReadAllText(journalPath);
        incremental.Record(Q(at.AddMinutes(1503), 24));
        Require(incremental.Error is null && !File.Exists(journalPath) && new QuotaHistory(journalFolder).Read().Length == 1504,
            "Compaction failed to publish all observations.");
        File.WriteAllText(journalPath, oldJournal);
        Require(new QuotaHistory(journalFolder).Read().Length == 1504, "Replaying a journal after snapshot replacement duplicated observations.");
        var coverageStart=new DateTimeOffset(2026,10,21,0,0,0,TimeSpan.FromHours(8));
        var coverageRows=new[] {
            new QuotaObservation(coverageStart.AddHours(-1),"PRO",40,coverageStart.AddDays(7),null,null,"private-account"),
            new QuotaObservation(coverageStart.AddHours(9),"PRO",60,coverageStart.AddDays(7),null,null,"private-account"),
            new QuotaObservation(coverageStart.AddHours(15),"PRO",64,coverageStart.AddDays(7),null,null,"private-account"),
            new QuotaObservation(coverageStart.AddDays(1),"PRO",70,coverageStart.AddDays(7),null,null,"private-account")};
        var coverage=Tab5QuotaTrend.CoverageFor(coverageRows,new(2026,10,22),3);
        Require(coverage[1].Date=="2026-10-21"&&coverage[1].FirstSample==coverageRows[1].At&&coverage[1].LastSample==coverageRows[2].At&&
            coverage[1].PreviousSample==coverageRows[0].At&&coverage[1].NextSample==coverageRows[3].At&&
            coverage[1].FirstWeeklyUsed==60&&coverage[1].LastWeeklyUsed==64,"Daily diagnostic bounds crossed local midnight.");
        var partialFour=QuotaHistory.Daily(coverageRows,new(2026,10,22),3,QuotaHistory.StatisticsZone)[1];
        Require(partialFour.Growth==24&&partialFour.CarryOver==20&&partialFour.Partial,"Previous day's baseline did not carry into resumed collection.");
        var observedBounds=new[] {
            coverageRows[0] with {At=coverageStart.AddDays(-1).AddHours(9).AddMinutes(42),Weekly=35},
            coverageRows[1] with {At=coverageStart.AddHours(17).AddMinutes(57),Weekly=61},
            coverageRows[2] with {At=coverageStart.AddHours(23).AddMinutes(59),Weekly=65},
            coverageRows[3] with {Weekly=65}};
        var carriedDays=QuotaHistory.Daily(observedBounds,new(2026,10,22),3,QuotaHistory.StatisticsZone);
        Require(carriedDays[1].Growth==30&&carriedDays[1].CarryOver==26&&carriedDays[1].Partial&&carriedDays[2].Growth==0,
            "Observed Oct21 boundaries must yield 30 with 26 carried once.");
        Require(QuotaHistory.AverageRecorded(carriedDays,new(2026,10,22)).Days==0,"Carry-over entered exact-day average.");
        var shiftedBounds=observedBounds.Select((x,i)=>x with {
            WeeklyReset=i==0 ? coverageStart.AddDays(4).AddHours(4).AddMinutes(54) : coverageStart.AddDays(6).AddHours(14).AddMinutes(32)
        }).ToArray();
        var shiftedCarry=QuotaHistory.Daily(shiftedBounds,new(2026,10,22),3,QuotaHistory.StatisticsZone)[1];
        Require(shiftedCarry.Growth==30&&shiftedCarry.CarryOver==26&&shiftedCarry.Partial&&shiftedCarry.Resets==0&&
            shiftedCarry.WindowChanges==1&&shiftedCarry.UncertainResets==0,
            "Unexplained future deadline change lost the observed 35-to-61 delta or invented a reset.");
        var officialAt=coverageStart.AddDays(2).AddHours(1).AddMinutes(10);
        var officialRows=new List<QuotaObservation> {
            new(officialAt.AddMinutes(-2),"PRO",51,officialAt.AddDays(6),null,null,"same-account"),
            new(officialAt.AddMinutes(-1),"PRO",55,officialAt.AddDays(6),null,null,"same-account")};
        officialRows.AddRange(Enumerable.Range(0,121).Select(i=>new QuotaObservation(officialAt.AddMinutes(i),"PRO",0,
            officialAt.AddDays(7).AddMinutes(i),null,null,"same-account")));
        officialRows.Add(officialRows[^1] with{At=officialAt.AddMinutes(121),Weekly=3});
        var officialDay=QuotaHistory.Daily(officialRows,new(2026,10,23),1,QuotaHistory.StatisticsZone)[0];
        Require(officialDay.Growth==7&&officialDay.Resets==1&&officialDay.UncertainResets==0&&officialDay.WindowChanges==0,
            "Observed unscheduled reset erased prior growth, counted restored balance as usage, or counted idle zero-window drift as more resets.");
        var redemption=new QuotaResetEvidence(new string('A',64),coverageStart.AddHours(10));
        var creditedBounds=shiftedBounds.Select((x,i)=>i==2?x with{ResetCredits=[redemption]}:x).ToArray();
        var creditedDay=QuotaHistory.Daily(creditedBounds,new(2026,10,22),3,QuotaHistory.StatisticsZone)[1];
        Require(creditedDay.Growth==65&&creditedDay.CarryOver==61&&creditedDay.Resets==1&&creditedDay.WindowChanges==0&&creditedDay.Partial,
            "Provider redemption evidence did not split an unobserved reset followed by higher usage.");
        foreach(var unrelated in new[]{
            creditedBounds.Select((x,i)=>i==2?x with{ResetCredits=[redemption with{RedeemedAt=coverageStart.AddDays(-2)}]}:x).ToArray(),
            creditedBounds.Append(creditedBounds[2] with{At=coverageStart.AddDays(1).AddHours(1),AccountFingerprint="another",ResetCredits=[redemption]}).Select((x,i)=>i==2?x with{ResetCredits=null}:x).ToArray()})
            Require(QuotaHistory.Daily(unrelated,new(2026,10,22),3,QuotaHistory.StatisticsZone)[1].Growth==30,
                "Old or another account's credit evidence fabricated a reset.");
        foreach(var variant in new[]{
            shiftedBounds.Select((x,i)=>i==0?x with{AccountFingerprint=null}:x).ToArray(),
            shiftedBounds.Select((x,i)=>i==0?x with{AccountFingerprint="other"}:x).ToArray(),
            shiftedBounds.Select((x,i)=>i==0?x with{Plan="PLUS"}:x).ToArray(),
            shiftedBounds.Select((x,i)=>i==0?x with{WeeklyReset=null}:x).ToArray()}) {
            var guarded=QuotaHistory.Daily(variant,new(2026,10,22),3,QuotaHistory.StatisticsZone)[1];
            Require(guarded.Growth==4&&guarded.CarryOver==0&&guarded.WindowChanges==0&&guarded.Partial,
                "Unverified identity, plan or window borrowed a cross-day positive difference.");
        }
        var unknownAccount=observedBounds.Select((x,i)=>i==1?x with {AccountFingerprint=null}:x).ToArray();
        var unknownAccountDay=QuotaHistory.Daily(unknownAccount,new(2026,10,22),3,QuotaHistory.StatisticsZone)[1];
        Require(unknownAccountDay.Growth is null&&unknownAccountDay.CarryOver==0&&unknownAccountDay.Partial,
            "Unverified resumed account must not inherit the previous account's cross-day baseline.");
        var lostWeekly=new[]{observedBounds[0],observedBounds[1] with {Weekly=null},observedBounds[2],observedBounds[3]};
        Require(QuotaHistory.Daily(lostWeekly,new(2026,10,22),3,QuotaHistory.StatisticsZone)[1].Growth==30,
            "Five-hour-only reading broke the last valid weekly baseline.");
        var crossedAccount=lostWeekly.Select((x,i)=>i==1?x with {AccountFingerprint="other"}:x).ToArray();
        Require(QuotaHistory.Daily(crossedAccount,new(2026,10,22),3,QuotaHistory.StatisticsZone)[1].Growth is null,
            "Missing weekly reading bridged across a different account.");
        foreach(bool scheduledReset in new[]{false,true}) {
            var resetRows=observedBounds.Select((x,i)=>i==0
                ?x with {Weekly=95,WeeklyReset=scheduledReset?coverageStart.AddHours(8):coverageStart.AddDays(2)}
                :x with {Weekly=i==1?3:7,WeeklyReset=coverageStart.AddDays(7)}).ToArray();
            var resetCarry=QuotaHistory.Daily(resetRows,new(2026,10,22),3,QuotaHistory.StatisticsZone)[1];
            Require(resetCarry.Growth==7&&resetCarry.Resets==1&&resetCarry.CarryOver==3&&resetCarry.Partial,
                "Reset during overnight absence must retain observed new segment without filling old window to 100.");
        }
        var unknownReset=observedBounds.Select((x,i)=>x with {Weekly=i==0?95:i==1?3:7}).ToArray();
        var uncertainCarry=QuotaHistory.Daily(unknownReset,new(2026,10,22),3,QuotaHistory.StatisticsZone)[1];
        Require(uncertainCarry.Growth==4&&uncertainCarry.Partial&&uncertainCarry.CarryOver==0,
            "A decline without reset evidence fabricated a cross-day reset.");
        Require(Tab5QuotaTrend.CoverageFor([],new(2026,10,22),1)[0].FirstSample is null&&
            !System.Text.Json.JsonSerializer.Serialize(coverage).Contains("private-account"),"Missing coverage or private identity exposed.");
        var ui = new QuotaHistory(Path.Combine(folder,"ui"));
        // Match the form's statistics day even when the runner uses UTC or another local zone.
        var statisticsNow = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, QuotaHistory.StatisticsZone);
        var today = new DateTimeOffset(statisticsNow.Date.AddHours(10), statisticsNow.Offset);
        for (int d = 6; d >= 0; d--) { ui.Record(Q(today.AddDays(-d), 20, today.AddDays(7))); ui.Record(Q(today.AddDays(-d).AddMinutes(2), 22 + d, today.AddDays(7))); }
        using var form = new QuotaTrendForm(ui);
        form.Show(); Application.DoEvents();
        var table = form.Controls.OfType<TableLayoutPanel>().Single().Controls.OfType<TabControl>().Single().TabPages[1].Controls.OfType<DataGridView>().Single();
        Require(table.Rows.Count == 7 && table.Rows.Cast<DataGridViewRow>().All(row => row.Cells[1].Value?.ToString() != "--"), "Known partial-day usage hidden.");
        using var bitmap = new Bitmap(form.Width, form.Height); form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
        bitmap.Save(Path.Combine(folder,"trend.png")); form.Hide();
        foreach (var size in new[] { new Size(680, 520), new Size(1100, 760) })
        foreach (var metric in new[] { 0, 1 })
        foreach (var details in new[] { false, true })
        {
            form.Size = size; form.SetTestView(metric, 1, details); form.Show(); Application.DoEvents();
            using var preview = new Bitmap(form.Width, form.Height); form.DrawToBitmap(preview, new Rectangle(Point.Empty, preview.Size));
            preview.Save(Path.Combine(folder, $"trend-{size.Width}-{metric}-{details}.png")); form.Hide();
        }
        CollectionAsync().GetAwaiter().GetResult();
        Console.WriteLine("QUOTA_HISTORY_SELF_TEST_OK baseline/growth/reset/gap/midnight/stale/duplicate/plan/restart/corrupt/UI; synthetic only");
    }

    internal static async Task CollectionAsync()
    {
        const string usage = """{"plan_type":"pro","rate_limit":{"primary_window":{"limit_window_seconds":604800,"used_percent":42,"reset_at":1791000000}}}""";
        var directory = Path.Combine(Path.GetTempPath(), "aibot-collection-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var midnight = new DateTimeOffset(2026, 12, 2, 0, 0, 0, TimeSpan.FromHours(8));
            foreach (var (time, shouldRetry) in new[] { (midnight.AddMinutes(-2), true), (midnight.AddMinutes(2), false) })
            {
                var store = new QuotaHistory(Path.Combine(directory, $"retry-{time.Hour}"));
                int attempts = 0;
                Task<string?> Read(string endpoint, CancellationToken ct)
                {
                    if (endpoint != "usage") return Task.FromResult<string?>(null);
                    if (++attempts == 1) throw new HttpRequestException("synthetic connection failure");
                    return Task.FromResult<string?>(usage);
                }
                try
                {
                    await QuotaService.CollectCodexAsync(Read, "PRO", "same-account", store, CancellationToken.None, time);
                }
                catch (HttpRequestException) when (!shouldRetry) { }
                if (attempts != (shouldRetry ? 2 : 1) || store.Read().Length != (shouldRetry ? 1 : 0))
                    throw new InvalidOperationException("Midnight retry did not respect the polling window or wrote a duplicate.");
            }
            foreach (var failure in new[] { "timeout", "network", "json", "http", "array", "null", "types" })
            {
                var history = new QuotaHistory(Path.Combine(directory, failure));
                Task<string?> Send(string endpoint, CancellationToken ct)
                {
                    if (endpoint == "usage") return Task.FromResult<string?>(usage);
                    if (history.Read().Length != 1) throw new InvalidOperationException("Usage not saved before optional credit request.");
                    return failure switch
                    {
                        "timeout" => Task.FromException<string?>(new TaskCanceledException()),
                        "network" => Task.FromException<string?>(new HttpRequestException()),
                        "json" => Task.FromResult<string?>("broken json"),
                        "array" => Task.FromResult<string?>("[]"),
                        "null" => Task.FromResult<string?>("null"),
                        "types" => Task.FromResult<string?>("{\"available_count\":\"invalid\",\"credits\":null}"),
                        _ => Task.FromResult<string?>(null)
                    };
                }
                var result = await QuotaService.CollectCodexAsync(Send,"PRO","synthetic-account",history,CancellationToken.None);
                if (result?.WeeklyPercent != 42 || result.Stale || new QuotaHistory(Path.Combine(directory,failure)).Read().Length != 1)
                    throw new InvalidOperationException("Optional credit failure lost valid usage: " + failure);
            }
            // CollectCodexAsync timestamps usage with UtcNow. Keep the synthetic redemption
            // safely within its 90-day retention window regardless of the test date.
            var redeemedAt = DateTimeOffset.UtcNow.AddDays(-1);
            var creditJson=$$"""
                {"events":[
                {"id":"used-private-id","kind":"redeemed","occurred_at":"{{redeemedAt:O}}"},
                {"id":"used-private-id","kind":"redeemed","occurred_at":"{{redeemedAt:O}}"},
                {"id":"not-use","kind":"granted","occurred_at":"{{redeemedAt.AddMinutes(1):O}}"},
                {"id":"expiry-is-not-use","kind":"expired","occurred_at":"{{redeemedAt.AddMinutes(1):O}}"},
                {"id":"no-time","kind":"redeemed"},
                {"id":"wrong-kind","kind":"unknown","occurred_at":"{{redeemedAt:O}}"}
                ],"next_cursor":"next /?"}
                """;
            var evidenceHistory=new QuotaHistory(Path.Combine(directory,"evidence"));
            var calls=new List<string>();
            Task<string?> CreditSend(string endpoint,CancellationToken _) {
                calls.Add(endpoint);
                return endpoint switch {
                    "usage"=>Task.FromResult<string?>(usage),
                    "rate-limit-reset-credits"=>Task.FromException<string?>(new HttpRequestException()),
                    "rate-limit-reset-credits/history"=>Task.FromResult<string?>(creditJson),
                    "rate-limit-reset-credits/history?cursor=next%20%2F%3F"=>Task.FromException<string?>(new TaskCanceledException()),
                    _=>throw new InvalidOperationException("Unexpected optional endpoint")};
            }
            await QuotaService.CollectCodexAsync(CreditSend,"PRO","synthetic-account",evidenceHistory,CancellationToken.None);
            var first=evidenceHistory.Read().Single();
            if(first.ResetCredits?.Length!=1||first.ResetCredits[0].RedeemedAt!=redeemedAt)
                throw new InvalidOperationException("Provider redemption evidence was not retained once.");
            var detailed=QuotaService.ParseCodex(usage) with{UpdatedAt=first.At.AddMinutes(1),ResetCreditRedemptions=QuotaService.ParseCodexResetHistory(creditJson).Events};
            evidenceHistory.Record(detailed,"synthetic-account");evidenceHistory.RecordResetEvidence(detailed,"synthetic-account");
            evidenceHistory.RecordResetEvidence(detailed,"wrong-account");
            var persisted=new QuotaHistory(Path.Combine(directory,"evidence")).Read();
            var saved=File.ReadAllText(Path.Combine(directory,"evidence","codex-quota-history.json"))+
                File.ReadAllText(Path.Combine(directory,"evidence","codex-quota-history.jsonl"));
            using var historyStatus=System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(evidenceHistory.ResetCreditHistoryStatus));
            if(persisted.Sum(x=>x.ResetCredits?.Length??0)!=1||saved.Contains("used-private-id")||
                System.Text.Json.JsonSerializer.Serialize(detailed).Contains("IdHash")||calls.Count!=4||
                historyStatus.RootElement.GetProperty("complete").GetBoolean()||
                historyStatus.RootElement.GetProperty("error").GetString()!="timeout_or_cancelled")
                throw new InvalidOperationException("Repeated credit polling duplicated events or exposed opaque identifiers.");
            // Independently pin the exact production evidence-retention boundaries to a
            // fixed observation clock. Reject the cutoff itself, older and future events.
            var boundaryAt = new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);
            var cutoff = boundaryAt.AddDays(-90);
            var inside = new QuotaResetEvidence(new string('A', 64), cutoff.AddSeconds(1));
            var current = new QuotaResetEvidence(new string('B', 64), boundaryAt);
            var boundarySample = QuotaService.ParseCodex(usage) with
            {
                UpdatedAt = boundaryAt,
                ResetCreditRedemptions = [inside, current,
                    new(new string('C', 64), cutoff),
                    new(new string('D', 64), cutoff.AddSeconds(-1)),
                    new(new string('E', 64), boundaryAt.AddSeconds(1))]
            };
            var boundaryFolder = Path.Combine(directory, "retention-boundary");
            var boundaryHistory = new QuotaHistory(boundaryFolder);
            boundaryHistory.Record(boundarySample, "synthetic-account");
            boundaryHistory.RecordResetEvidence(boundarySample, "synthetic-account");
            foreach (var checkedHistory in new[] { boundaryHistory, new QuotaHistory(boundaryFolder) })
            {
                var retained = checkedHistory.Read().Single().ResetCredits;
                if (retained is not { Length: 2 } || !retained.Contains(inside) || !retained.Contains(current))
                    throw new InvalidOperationException("Reset evidence retention did not enforce the exact 90-day cutoff and observation-time upper bound.");
            }
            var emptyHistory=new QuotaHistory(Path.Combine(directory,"empty-history"));
            await QuotaService.CollectCodexAsync((endpoint,_)=>Task.FromResult<string?>(endpoint=="usage"?usage:
                endpoint.EndsWith("/history",StringComparison.Ordinal)?"{\"events\":[],\"next_cursor\":null}":null),
                "PRO","synthetic-account",emptyHistory,CancellationToken.None);
            using var emptyStatus=System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(emptyHistory.ResetCreditHistoryStatus));
            if(!emptyStatus.RootElement.GetProperty("complete").GetBoolean()||
                emptyStatus.RootElement.GetProperty("error").ValueKind!=System.Text.Json.JsonValueKind.Null||emptyHistory.Read().Single().Weekly!=42)
                throw new InvalidOperationException("A successfully fetched empty history was confused with unavailable history.");
            Console.WriteLine("QUOTA_COLLECTION_SELF_TEST_OK usage survives optional credit/history failures; provider redemption pages persisted once; grants/expiry/unknown excluded; encoded cursor; restart/privacy");
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory,true); }
    }
}

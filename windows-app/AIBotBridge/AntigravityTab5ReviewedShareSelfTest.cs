using System.Text;
using System.Text.Json;

namespace AIBotBridge;

// Synthetic pure history pagination, authorization and consent tests.
// No RPC registration, bridge launch, account, CLI, storage or network.
internal static class AntigravityTab5ReviewedShareSelfTest
{
    internal static void Run()
    {
        void Check(bool value, string message)
        {
            if (!value) throw new InvalidOperationException("Reviewed share: " + message);
        }
        AntigravityApprovedPreview Preview(string title, string text, string role = "assistant") =>
            new(title, new[] { new AntigravityApprovedMessage(role, text) });
        var longText = new string('"', 16 * 1024); // Worst-case default JSON escaping
        var cjk = new string('界', 5459) + "\n\t末";
        var turnMessages = new AntigravityApprovedMessage[] {
            new("assistant","Initial greeting",0),
            new("user","Question\n\tDetails",1), new("assistant",longText,1), new("assistant",cjk,1),
            new("assistant","Reply with omitted original user text",2),
            new("user","Incomplete next question",3)
        };
        var first = new AntigravityApprovedPreview("Reviewed one", turnMessages, filtered:true, truncated:true);
        var second = Preview("另一个", "合成普通文本 B", "user");
        var empty = new AntigravityApprovedPreview("Only approved title", [], filtered:true);
        var active = new[] { first, second, empty };
        var share = new AntigravityTab5ReviewedShare();
        var owner = new object(); var other = new object(); var pair = new object(); var differentPair = new object();

        Check(share.ReadCatalog(pair, "r1", 10) is null, "default off");
        Check(!share.Begin(owner, null, "r1", true, active, 10), "missing pairing");
        Check(!share.Begin(owner, pair, null, true, active, 10), "not registered / disabled activity");
        Check(!share.Begin(owner, pair, "r1", false, active, 10), "disconnected local source");
        Check(!share.Begin(owner, pair, "r1", true, active, -1), "invalid clock");

        var invalid = new IReadOnlyList<AntigravityApprovedPreview>[]
        {
            Array.Empty<AntigravityApprovedPreview>(),
            Enumerable.Repeat(first, AntigravityTab5ReviewedShare.MaximumSessions + 1).ToArray(),
            new[] { Preview(new string('a', 97), "text") },
            new[] { Preview("title", new string('"', AntigravityTab5ReviewedShare.MaximumMessageBytes + 1)) },
            new[] { Preview("title", new string('界', 5462)) },
            new[] { Preview("title", "tool", "tool") },
            new[] { new AntigravityApprovedPreview("title", Array.Empty<AntigravityApprovedMessage>()) },
            new[] { Preview("title\n", "text") },
            new[] { Preview("title", "text\0") },
            new[] { Preview("title", "\ud800") },
            new[] { Preview("title", "Synthetic /private/path") },
            new[] { Preview("title", "Example credential label") },
            new[] { Preview("title", "Line\rbreak") },
            new[] { new AntigravityApprovedPreview("title", Enumerable.Repeat(new AntigravityApprovedMessage("assistant", "a"), 513)) },
            new[] { new AntigravityApprovedPreview("title", Enumerable.Repeat(new AntigravityApprovedMessage("assistant", longText), 33)) },
            new[] { new AntigravityApprovedPreview("title", [new("assistant","Invalid first turn",1)]) },
            new[] { new AntigravityApprovedPreview("title", [new("user","One",0),new("user","Two",0)]) },
            new[] { new AntigravityApprovedPreview("title", [new("assistant","First",0),new("assistant","Missing ordinal",2)]) },
        };
        foreach (var source in invalid) Check(!AntigravityTab5ReviewedShare.TryFreeze(source, out _), "invalid/excessive plain text or turn accepted");
        var boundary = new AntigravityApprovedPreview(string.Concat(Enumerable.Repeat("a ", 47)) + "ab",
            Enumerable.Repeat(new AntigravityApprovedMessage("assistant", longText), 32));
        Check(AntigravityTab5ReviewedShare.TryFreeze(Enumerable.Repeat(boundary,4).ToArray(),out _), "full 2 MiB bound did not paginate");

        var mutableMessages = new List<AntigravityApprovedMessage> { new("assistant", "Synthetic approved original") };
        var mutable = new List<AntigravityApprovedPreview> { first, second, empty, new("Mutable fixture", mutableMessages) };
        Check(share.Begin(owner, pair, "r1", true, mutable, 10, notBeforeIssuedAt:12000), "explicit local batch grant");
        mutableMessages[0] = new("assistant", "CHANGED AFTER REVIEW"); mutable.Clear();
        Check(share.ReadCatalog(pair,"r1",10,11999) is null, "pre-grant list disclosed newer grant");
        var catalog = share.ReadCatalog(pair, "r1", 10,12000)!;
        Check(catalog.Sessions.Count == 4 && catalog.Sessions.Select(x => x.Id).Distinct().Count() == 4
            && catalog.Sessions.Select(x => x.Snapshot).Distinct().Count() == 4, "reviewed list or opaque aliases");
        Check(catalog.Share.Length == 32 && catalog.Sessions.All(entry => entry.Id.Length == 32 && entry.Snapshot.Length == 32), "explicit opaque identifiers");
        Check(!share.Begin(other, pair, "r1", true, active, 15), "owner replacement without revocation");
        var entry = catalog.Sessions[0];
        Check(entry.MessageCount == turnMessages.Length && entry.TurnCount == 4 && entry.Filtered && entry.Truncated
            && entry.PageCount > 4, "truthful turn/omission metadata");

        var json = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        int totalPages = 0;
        var rebuilt = new Dictionary<int, StringBuilder>();
        var nextPart = new Dictionary<int, int>();
        for (int turn = 0; turn < entry.TurnCount; turn++)
        {
            var initial = share.ReadHistory(pair,"r1",catalog.Share,entry.Id,entry.Snapshot,turn,0,20,12000)!;
            int count = initial.PageCount;
            totalPages += count;
            for (int page = 0; page < count; page++)
            {
                var history = share.ReadHistory(pair,"r1",catalog.Share,entry.Id,entry.Snapshot,turn,page,20,12000)!;
                Check(history.Turn == turn && history.Page == page && history.PageCount == count && history.TurnCount == 4,
                    "page/turn identity");
                var bytes = JsonSerializer.SerializeToUtf8Bytes(new { status=200, body=new { v=2, share=history.Share,id=history.Id,
                    snapshot=history.Snapshot,turn=history.Turn,turnCount=history.TurnCount,page=history.Page,
                    pageCount=history.PageCount,entries=history.Entries } },json);
                Check(bytes.Length<=AntigravityTab5ReviewedShare.MaximumResponseBytes,"actual escaped JSON exceeded cap");
                Check(history.Entries.Count is >0 and <=AntigravityTab5ReviewedShare.MaximumFragmentsPerPage,"fragment count");
                foreach (var fragment in history.Entries)
                {
                    Check(fragment.Message >= 0 && fragment.Message < turnMessages.Length &&
                        turnMessages[fragment.Message].Turn == turn && turnMessages[fragment.Message].Role == fragment.Role,
                        "fragment escaped its source turn");
                    Check(Encoding.UTF8.GetByteCount(fragment.Text)<=AntigravityTab5ReviewedShare.MaximumFragmentBytes &&
                        fragment.Parts>=1 && fragment.Parts<=AntigravityTab5ReviewedShare.MaximumParts, "UTF8 fragment bounds");
                    if (!rebuilt.TryGetValue(fragment.Message,out var builder))
                    { rebuilt[fragment.Message] = builder = new(); nextPart[fragment.Message] = 0; }
                    Check(fragment.Part == nextPart[fragment.Message]++, "fragment order");
                    builder.Append(fragment.Text);
                }
            }
        }
        Check(totalPages==entry.PageCount && rebuilt.Count==turnMessages.Length, "aggregate pagination");
        for(int i=0;i<turnMessages.Length;i++) Check(rebuilt[i].ToString()==turnMessages[i].Text,"lossless approved text");
        var otherEntry=catalog.Sessions[1];
        Check(share.ReadHistory(pair,"r1",catalog.Share,otherEntry.Id,otherEntry.Snapshot,0,0,20)!.Entries.Single().Text=="合成普通文本 B","session switch");
        var emptyEntry=catalog.Sessions[2];
        Check(emptyEntry.MessageCount==0&&emptyEntry.TurnCount==0&&emptyEntry.PageCount==0&&emptyEntry.Filtered &&
            share.ReadHistory(pair,"r1",catalog.Share,emptyEntry.Id,emptyEntry.Snapshot,0,0,20) is null,"no fabricated empty turn");
        var mutableEntry=catalog.Sessions[3];
        Check(share.ReadHistory(pair,"r1",catalog.Share,mutableEntry.Id,mutableEntry.Snapshot,0,0,20)!.Entries.Single().Text
            =="Synthetic approved original","snapshot mutated after approval");

        Check(share.ReadHistory(pair,"r1",catalog.Share,entry.Id,otherEntry.Snapshot,0,0,20) is null,"cross-snapshot alias");
        Check(share.ReadHistory(pair,"r1",catalog.Share,new string('0',32),entry.Snapshot,0,0,20) is null,"unknown alias");
        Check(share.ReadHistory(pair,"r1",new string('0',32),entry.Id,entry.Snapshot,0,0,20) is null,"unknown grant");
        Check(share.ReadHistory(pair,"r1",catalog.Share,entry.Id,entry.Snapshot,4,0,20) is null,"wrong turn");
        Check(share.ReadHistory(pair,"r1",catalog.Share,entry.Id,entry.Snapshot,0,99,20) is null,"wrong page");
        Check(share.CanLease(pair,"r1",catalog.Share,null,null,2999,12000)&&
            share.CanLease(pair,"r1",catalog.Share,entry.Id,entry.Snapshot,2999,12000)&&
            !share.CanLease(pair,"r1",catalog.Share,entry.Id,otherEntry.Snapshot,2999,12000),"opaque visible lease");
        Check(!share.Observe(other,pair,"r1",true,2999),"foreign owner heartbeat");
        Check(!share.CanLease(pair,"r1",catalog.Share,null,null,3010,12000)&&share.ReadCatalog(pair,"r1",3010) is null,
            "device lease renewed expired LOCAL consent");
        Check(!share.Observe(owner,pair,"r1",true,3011),"stale consent revived");

        Check(share.Begin(owner,pair,"r1",true,active,4000),"renew explicit grant");
        var before=share.ReadCatalog(pair,"r1",4001)!;
        Check(share.Observe(owner,pair,"r1",true,6000)&&share.IsCurrent(pair,"r1",before.Share,6001),"valid local heartbeat");
        share.Revoke(owner);
        Check(!share.IsCurrent(pair,"r1",before.Share,6002)&&!share.Observe(owner,pair,"r1",true,6003),"revoke in-flight");
        Check(share.Begin(owner,pair,"r1",true,active,7000),"select again");
        var previous=share.ReadCatalog(pair,"r1",7001)!;
        Check(share.Begin(owner,pair,"r1",true,new[]{second},7002),"explicit batch replacement");
        var next=share.ReadCatalog(pair,"r1",7002)!;
        Check(next.Share!=previous.Share&&next.Sessions[0].Id!=previous.Sessions[1].Id&&next.Sessions[0].Snapshot!=previous.Sessions[1].Snapshot,
            "replacement rotates all opaque tokens");
        Check(!share.IsCurrent(pair,"r1",previous.Share,7002)&&!share.CanLease(pair,"r1",share: previous.Share,id:null,snapshot:null,now:7002),
            "prior in-flight/lease not revoked");
        Check(share.ReadCatalog(differentPair,"r1",7003) is null&&share.ReadCatalog(pair,"r1",7004) is null,"pair replacement");
        Check(share.Begin(owner,pair,"r1",true,active,8000),"new grant");
        Check(share.ReadCatalog(pair,"r2",8001) is null&&share.ReadCatalog(pair,"r1",8002) is null,"registration change");
        Check(share.Begin(owner,pair,"r1",true,active,9000),"new grant");
        Check(!share.Observe(owner,pair,"r1",false,9001)&&share.ReadCatalog(pair,"r1",9002) is null,"disconnect");
        Check(share.Begin(owner,pair,"r1",true,active,10000),"new grant");
        Check(share.ReadCatalog(pair,null,10001) is null&&share.ReadCatalog(pair,"r1",10002) is null,"activity disabled");
        Check(share.Begin(owner,pair,"r1",true,active,11000),"new grant");
        Check(!share.Begin(owner,pair,"r1",true,[],11001)&&share.ReadCatalog(pair,"r1",11002) is null,"failed replacement retained old grant");
        Console.WriteLine("ANTIGRAVITY_REVIEWED_SHARE_PURE_OK v2 multi-session, logical turns, lossless 4KiB pages, local consent, opaque lease, stale/revoke isolation");
    }
}

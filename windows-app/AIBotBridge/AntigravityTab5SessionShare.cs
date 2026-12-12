namespace AIBotBridge;

// Only these fixed connection-state strings may leave the local ACP window.
// Owner and pairing object identities are process-local consent bindings, never
// serialized. A missed window heartbeat expires the binding rather than
// continuing to report a last-known connected state.
internal sealed record AntigravitySessionSummary(string Scope,string State);
internal sealed class AntigravityTab5SessionShare
{
    internal const long FreshMilliseconds=3000;
    private readonly object _sync=new();
    private object? _owner,_pairing;
    private string? _registration;
    private AntigravitySessionState _state;
    private long _seenAt,_generation;
    internal long Generation {get{lock(_sync)return _generation;}}
    private void ClearLocked(){if(_owner is null)return;_owner=_pairing=null;_registration=null;_generation++;}
    private void ExpireLocked(object? pairing,string? registration,long now){
        if(_owner is not null&&(registration is null||_registration!=registration||!ReferenceEquals(_pairing,pairing)||now-_seenAt is <0 or >=FreshMilliseconds))ClearLocked();
    }
    internal bool Begin(object owner,object? pairing,string? registration,AntigravitySessionState state,long now){
        lock(_sync){
            ExpireLocked(pairing,registration,now);
            if(!Enum.IsDefined(state)||registration is null||pairing is null||_owner is not null&&!ReferenceEquals(_owner,owner))return false;
            _owner=owner;_pairing=pairing;_registration=registration;_state=state;_seenAt=now;_generation++;return true;
        }
    }
    internal bool Observe(object owner,object? pairing,string? registration,AntigravitySessionState state,long now){
        lock(_sync){
            ExpireLocked(pairing,registration,now);
            if(!ReferenceEquals(_owner,owner))return false;
            if(!Enum.IsDefined(state)){ClearLocked();return false;}
            if(_state!=state){_state=state;_generation++;}_seenAt=now;return true;
        }
    }
    // An opaque preview approval may only bind to the same live connected
    // locally owned status-consent generation.
    internal long? ConnectedGeneration(object owner,object? pairing,string? registration,long now){
        lock(_sync){
            ExpireLocked(pairing,registration,now);
            return ReferenceEquals(_owner,owner)&&_owner is not null&&_state==AntigravitySessionState.Connected?_generation:null;
        }
    }
    internal void Clear(object owner){lock(_sync){if(ReferenceEquals(_owner,owner))ClearLocked();}}
    internal void ClearAll(){lock(_sync)ClearLocked();}
    internal (long Generation,AntigravitySessionSummary? Summary) Capture(object? pairing,string? registration,long now){
        lock(_sync){
            ExpireLocked(pairing,registration,now);
            return (_generation,_owner is null?null:new("owned_cli_acp",WireState(_state)));
        }
    }
    internal static string WireState(AntigravitySessionState state)=>state switch {
        AntigravitySessionState.Idle=>"idle",AntigravitySessionState.Connecting=>"connecting",AntigravitySessionState.Connected=>"connected",
        AntigravitySessionState.MissingExecutable=>"missing_executable",AntigravitySessionState.MissingWorkspace=>"missing_workspace",
        AntigravitySessionState.LoginRequired=>"login_required",AntigravitySessionState.Incompatible=>"incompatible",
        AntigravitySessionState.Disconnected=>"disconnected",AntigravitySessionState.Unavailable=>"unavailable",_=>throw new ArgumentOutOfRangeException(nameof(state))
    };
}

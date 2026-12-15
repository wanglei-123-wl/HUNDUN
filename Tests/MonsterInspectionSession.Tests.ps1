$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$messages = (Get-Content -LiteralPath (Join-Path $root 'Assets/代码/Scripts/Monster/Network/MonsterInspectionMessages.cs') -Raw) -replace '(?m)^using [^\r\n]+;\r?\n',''
$session = (Get-Content -LiteralPath (Join-Path $root 'Assets/代码/Scripts/Monster/Network/MonsterInspectionSession.cs') -Raw) -replace '(?m)^using [^\r\n]+;\r?\n',''
$harness = @'
public static class InspectionSessionCases
{
    private const string Scene = "11111111-1111-1111-1111-111111111111";
    private static int checks;
    private static void Check(bool value, string message) { checks++; if (!value) throw new Exception(message); }
    private static Game.MonsterInspection.MonsterInspectRequest Start(Game.MonsterInspection.MonsterInspectionSession s, double now=0)
    {
        string message;
        var request=s.Begin(1,Scene,"A",2,10,now,out message);
        Check(request!=null,message); return request;
    }
    private static Game.MonsterInspection.MonsterInspectResponse Reply(Game.MonsterInspection.MonsterInspectRequest q)
    {
        return new Game.MonsterInspection.MonsterInspectResponse {
            msgId="monster_inspect_result",type="monster_inspect_result",requestSequence=q.requestSequence,
            sceneSessionId=q.sceneSessionId,sceneId="world_001",monsterInstanceId=q.monsterInstanceId,spawnGeneration=q.spawnGeneration,
            success=true,dropDescription=" 青岳装备：80%\r\n灵石：100%\n<b>原样</b> 😀 ",dropDescriptionVersion=3,
            monster=new Game.MonsterInspection.MonsterInspectionAttributes {name="怪物",level=2,hp=80,maxHp=100,attack=0,defense=9,
                magicAttack=13,magicDefense=8,damageType="magic",critRateBps=200,critDamageBps=15000,combatRevision=1}}
        ;
    }
    private static Game.MonsterInspection.InspectionReply Receive(Game.MonsterInspection.MonsterInspectionSession s,
        Game.MonsterInspection.MonsterInspectResponse r, double now=0, long epoch=1, string scene=Scene, string id="A", long gen=2,long selection=10)
    { string message; return s.Receive(r,epoch,scene,id,gen,selection,now,out message); }
    public static string Run()
    {
        var s=new Game.MonsterInspection.MonsterInspectionSession(); var q=Start(s); var r=Reply(q);
        Check(q.msgId=="monster_inspect" && q.type==q.msgId && q.requestSequence==1 && q.spawnGeneration==2,"request identity");
        Check(Receive(s,r)==Game.MonsterInspection.InspectionReply.Applied,"valid result applies");
        Check(s.Result.dropDescription==r.dropDescription && !s.Pending && s.Active,"text preserved, no ongoing polling");
        string display=Game.MonsterInspection.MonsterInspectionSession.FormatAttributes(r.monster);
        Check(display.Split('\n').Length==6 && display.Contains("物理攻击：0") && display.Contains("攻击类型：魔法"),"six selected attributes including valid zero");
        Check(!display.Contains("生命") && !display.Contains("暴击") && !display.Contains("80"),"HP and crit are not displayed");
        Check(Receive(s,r)==Game.MonsterInspection.InspectionReply.Ignored,"duplicate result ignored");
        s.Close(); Check(Receive(s,r)==Game.MonsterInspection.InspectionReply.Ignored,"closed window cannot reopen");
        string message;
        Check(s.Begin(1,Scene,"A",2,10,.5,out message)==null,"local cooldown survives close");
        var next=Start(s,1.1); Check(next.requestSequence==2,"query sequence monotonic");
        Check(Receive(s,r,1.2)==Game.MonsterInspection.InspectionReply.Ignored && s.Pending,"old request cannot replace current request");
        r=Reply(next);
        Check(Receive(s,r,1.2,selection:11)==Game.MonsterInspection.InspectionReply.Ignored,"same target reselect invalidates old selection");
        Check(Receive(s,r,1.2,id:"B")==Game.MonsterInspection.InspectionReply.Ignored,"target switch invalidates old response");
        Check(Receive(s,r,1.2,gen:3)==Game.MonsterInspection.InspectionReply.Ignored,"new life with same ID invalidates old response");
        Check(Receive(s,r,1.2,epoch:2)==Game.MonsterInspection.InspectionReply.Ignored,"reconnect invalidates old response");
        Check(Receive(s,r,1.2,scene:"22222222-2222-2222-2222-222222222222")==Game.MonsterInspection.InspectionReply.Ignored,"scene transfer invalidates old response");
        Check(Receive(s,r,1.2)==Game.MonsterInspection.InspectionReply.Applied,"matching pending query still applies");
        s=new Game.MonsterInspection.MonsterInspectionSession(); r=Reply(Start(s));
        r.success=false;r.message="目标已死亡";
        Check(Receive(s,r)==Game.MonsterInspection.InspectionReply.Failed && !s.Active && s.Result==null,"server death error clears state");
        s=new Game.MonsterInspection.MonsterInspectionSession(); r=Reply(Start(s));
        Check(s.CheckTimeout(5,out message) && !s.Pending,"timeout at five seconds");
        Check(Receive(s,r,5.1)==Game.MonsterInspection.InspectionReply.Ignored,"late response after timeout ignored");
        s=new Game.MonsterInspection.MonsterInspectionSession(); r=Reply(Start(s));
        Check(Receive(s,r,5.1)==Game.MonsterInspection.InspectionReply.Failed,"late reply cannot beat next-frame timeout check");
        foreach(string bad in new[]{new string('药',2001),string.Join("\n",new string[51]),"bad\0text"})
        {s=new Game.MonsterInspection.MonsterInspectionSession();r=Reply(Start(s));r.dropDescription=bad;Check(Receive(s,r)==Game.MonsterInspection.InspectionReply.Failed,"invalid description rejected");}
        s=new Game.MonsterInspection.MonsterInspectionSession();r=Reply(Start(s));r.dropDescription="";
        Check(Receive(s,r)==Game.MonsterInspection.InspectionReply.Applied,"empty description is successful");
        s=new Game.MonsterInspection.MonsterInspectionSession();r=Reply(Start(s));r.dropDescription=new string('药',2000);
        Check(Receive(s,r)==Game.MonsterInspection.InspectionReply.Applied,"2000 characters preserved");
        s=new Game.MonsterInspection.MonsterInspectionSession();r=Reply(Start(s));r.dropDescription=string.Join("\r\n",new string[50]);
        Check(Receive(s,r)==Game.MonsterInspection.InspectionReply.Applied,"fifty CRLF lines accepted");
        s=new Game.MonsterInspection.MonsterInspectionSession();r=Reply(Start(s));r.monster.damageType="unknown";
        Check(Receive(s,r)==Game.MonsterInspection.InspectionReply.Failed,"unknown attack type rejected");
        s=new Game.MonsterInspection.MonsterInspectionSession();r=Reply(Start(s));r.monster.hp=0;
        Check(Receive(s,r)==Game.MonsterInspection.InspectionReply.Failed,"success with dead monster cannot open panel");
        s=new Game.MonsterInspection.MonsterInspectionSession();r=Reply(Start(s));r.dropDescriptionVersion=1;
        Check(Receive(s,r)==Game.MonsterInspection.InspectionReply.Applied,"history restore can use older description table version");
        s=new Game.MonsterInspection.MonsterInspectionSession();
        Check(s.Begin(1,"invalid","A",0,1,0,out message)==null,"invalid scene session cannot send");
        return "PASS: "+checks+" inspection session and six-field formatting checks.";
    }
}
'@
Add-Type -TypeDefinition ("using System; using System.Globalization; public class NetMessageBase { public string msgId, type; }`n" + $messages + "`n" + $session + "`n" + $harness) -ErrorAction Stop
[InspectionSessionCases]::Run()

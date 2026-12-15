using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using Game.MonsterInspection;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// Reads the real scene and exercises its view in memory; never saves the scene.
public static class MonsterInspectionPanelSmokeTest
{
    [Serializable] private sealed class Envelope { public string msgId,sceneSessionId; public bool success; public long reliableMessageId; }
    [Serializable] private sealed class MonsterRow { public string monsterInstanceId; public long spawnGeneration; }
    [Serializable] private sealed class Snapshot { public MonsterRow[] monsters; }
    [Serializable] private sealed class Ack { public string msgId="battle_outbox_ack",type="battle_outbox_ack"; public long reliableMessageId; }
    [Serializable] private sealed class Report { public string[] checks; public bool realTcp; }
    private static readonly List<string> Checks = new List<string>();
    [Serializable] private sealed class ProbeRequest { public int port; public string output; }
    private static ProbeRequest attachedRequest;

    // An explicit local request may run once after a script reload. No polling or
    // automatic tests on normal editor updates.
    [InitializeOnLoadMethod]
    private static void RunRequestedProbe()
    {
        if (File.Exists(Path.Combine(Application.dataPath,"../Temp/MonsterInspectionSmokeRequest.json")))
            EditorApplication.delayCall += Run;
    }

    private static string Output => attachedRequest?.output ?? Environment.GetEnvironmentVariable("MONSTER_INSPECTION_OUTPUT");

    [MenuItem("Tools/Tests/Monster Inspection Panel")]
    public static void Run()
    {
        Scene scene=default;
        Scene previousActive=SceneManager.GetActiveScene();
        string temporaryScene=null;
        try
        {
            string requestPath=Path.Combine(Application.dataPath,"../Temp/MonsterInspectionSmokeRequest.json");
            if (File.Exists(requestPath))
            {
                attachedRequest=JsonUtility.FromJson<ProbeRequest>(File.ReadAllText(requestPath));
                File.Delete(requestPath);
            }
            Checks.Clear();
            // Unity 2022.3 has no public OpenPreviewScene(path). Load a disposable
            // copy additively, so the user's open scene and unsaved edits stay intact.
            temporaryScene=AssetDatabase.GenerateUniqueAssetPath("Assets/代码/Editor/__MonsterInspectionPreview.unity");
            if (!AssetDatabase.CopyAsset("Assets/美术/Scenes/WorldShell.unity",temporaryScene))
                throw new IOException("Could not copy the inspection test scene");
            scene=EditorSceneManager.OpenScene(temporaryScene,OpenSceneMode.Additive);
            var panel=scene.GetRootGameObjects().SelectMany(r=>r.GetComponentsInChildren<MonsterInspectionPanelToggle>(true)).Single();
            var background=Reference<GameObject>(panel,"panelContent");
            var name=Reference<TMP_Text>(panel,"monsterName");
            var attributes=Reference<TMP_Text>(panel,"attributesText");
            var drops=Reference<TMP_Text>(panel,"dropsText");
            var attributesScroll=Reference<ScrollRect>(panel,"attributesScroll");
            var dropsScroll=Reference<ScrollRect>(panel,"dropsScroll");
            Check(name.gameObject.name=="怪物名称" && name.transform.parent==background.transform,"title binds to main name TMP");
            Check(attributes.transform.parent==attributesScroll.content && attributes.gameObject.name=="属性","attributes bind to upper scroll content");
            Check(drops.transform.parent==dropsScroll.content && drops.gameObject.name=="掉落","drops bind to lower scroll content");
            Check(attributesScroll!=dropsScroll && name!=attributes && attributes!=drops,"three text fields and two scrolls remain independent");
            Check(background.transform.Find("属性").GetComponent<TMP_Text>().text=="属性：","attribute heading retained");
            Check(background.transform.Find("掉落").GetComponent<TMP_Text>().text=="掉落：","drop heading retained");
            Check(!background.activeSelf,"scene starts with closed panel");
            Invoke(panel,"Awake");
            Check(!name.richText && !attributes.richText && !drops.richText,"all server text uses plain text rendering");
            Check(!attributesScroll.horizontal && attributesScroll.vertical && !dropsScroll.horizontal && dropsScroll.vertical,"vertical-only scrolling");

            int port=attachedRequest?.port ?? 0;
            if (port<=0) int.TryParse(Environment.GetEnvironmentVariable("MONSTER_INSPECTION_TEST_PORT"),out port);
            bool tcp=port>0;
            MonsterInspectResponse response=tcp ? Query(port) : Sample();
            background.SetActive(true);
            Canvas.ForceUpdateCanvases();
            Invoke(panel,"Render",response);
            Canvas.ForceUpdateCanvases();
            Check(name.text==response.monster.name,"server name displayed at title");
            Check(attributes.text.Split('\n').Length==6 && attributes.text.Contains("等级：") && attributes.text.Contains("物理攻击：")
                && attributes.text.Contains("物理防御：") && attributes.text.Contains("魔法攻击：") && attributes.text.Contains("魔法防御：")
                && attributes.text.Contains("攻击类型："),"six approved attribute rows displayed");
            Check(!attributes.text.Contains("生命") && !attributes.text.Contains("暴击") && !attributes.text.Contains("血量"),"HP and both crit attributes hidden");
            Check(drops.text==response.dropDescription && drops.text.Contains("80%") && drops.text.Contains("100%"),"GM names, percentages and line endings displayed unchanged");
            Check(drops.text.Contains("<b>") && !drops.richText,"GM markup is visible text");
            Check(dropsScroll.content.rect.height>dropsScroll.viewport.rect.height,"long GM text grows scrolling content");
            dropsScroll.verticalNormalizedPosition=0;
            Check(dropsScroll.content.anchoredPosition.y>0,"lower scroll can reach remaining lines");
            Check(dropsScroll.viewport.GetComponent<Mask>()!=null || dropsScroll.viewport.GetComponent<RectMask2D>()!=null,"drop viewport clips overflow");
            response.dropDescription="";
            Invoke(panel,"Render",response);
            Check(drops.text=="暂未填写掉落说明","empty text does not claim no drops");
            Invoke(panel,"ClosePanel");
            Check(!background.activeSelf && name.text=="" && attributes.text=="" && drops.text=="","close clears all old content");
            VerifyGenerationSelection(scene);
            string output=Output;
            if (!string.IsNullOrEmpty(output))
            {
                Directory.CreateDirectory(output);
                File.WriteAllText(Path.Combine(output,"editor-results.json"),JsonUtility.ToJson(new Report {checks=Checks.ToArray(),realTcp=tcp},true));
            }
            UnityEngine.Debug.Log("MONSTER_INSPECTION_UNITY_PASS "+Checks.Count+" checks; realTcp="+tcp);
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }
        catch (Exception error)
        {
            UnityEngine.Debug.LogException(error);
            if (!string.IsNullOrEmpty(Output)) File.WriteAllText(Path.Combine(Output,"editor-failure.txt"),error.ToString());
            if (Application.isBatchMode) EditorApplication.Exit(1); else throw;
        }
        finally
        {
            if (scene.IsValid()) EditorSceneManager.CloseScene(scene,true);
            if (previousActive.IsValid() && previousActive.isLoaded) SceneManager.SetActiveScene(previousActive);
            if (temporaryScene!=null) AssetDatabase.DeleteAsset(temporaryScene);
            attachedRequest=null;
        }
    }

    private static MonsterInspectResponse Query(int port)
    {
        using(var tcp=new TcpClient())
        {
            var connection=tcp.BeginConnect("127.0.0.1",port,null,null);
            if (!connection.AsyncWaitHandle.WaitOne(8000)) throw new TimeoutException("Gate fixture connect timeout");
            tcp.EndConnect(connection); tcp.ReceiveTimeout=8000; tcp.SendTimeout=8000;
            using(var stream=tcp.GetStream()) using(var reader=new StreamReader(stream,Encoding.UTF8,false,4096,true))
            {
                Send(stream,JsonUtility.ToJson(new EnterWorldRequest {characterDbId=1,token="isolated-fixture"}));
                string scene=null; MonsterRow monster=null;
                for(int i=0;i<100 && (scene==null || monster==null);i++)
                {
                    string line=Read(reader,stream,out Envelope env);
                    if(env.msgId=="enter_world_result") { Check(env.success,"Unity entry accepted by real Gate"); scene=env.sceneSessionId; }
                    if(env.msgId=="monster_snapshot") monster=JsonUtility.FromJson<Snapshot>(line).monsters.Single();
                }
                Check(scene!=null && monster!=null,"real Gate supplies scene and monster life identity");
                var session=new MonsterInspectionSession();
                var request=session.Begin(1,scene,monster.monsterInstanceId,monster.spawnGeneration,1,0,out string message);
                Check(request!=null,"inspection request created for the selected life");
                string json=JsonUtility.ToJson(request); Send(stream,json);
                for(int i=0;i<100;i++)
                {
                    string line=Read(reader,stream,out Envelope env);
                    if(env.msgId!="monster_inspect_result") continue;
                    var response=JsonUtility.FromJson<MonsterInspectResponse>(line);
                    Check(session.Receive(response,1,scene,monster.monsterInstanceId,monster.spawnGeneration,1,1,out message)==InspectionReply.Applied,"Unity request/response interoperates with Gate");
                    Check(response.monster.attack==17 && response.monster.defense==9 && response.monster.magicAttack==13 && response.monster.magicDefense==8,"real Gate attribute values decoded");
                    string output=Output;
                    if(!string.IsNullOrEmpty(output))
                    {
                        File.WriteAllText(Path.Combine(output,"unity-request.json"),json);
                        File.WriteAllText(Path.Combine(output,"gate-result.json"),line);
                        string expected=File.ReadAllText(Path.Combine(output,"expected-drop.txt"));
                        Check(response.dropDescription==expected,"real TCP preserves GM description exactly");
                    }
                    return response;
                }
                throw new InvalidOperationException("No inspection result from Gate");
            }
        }
    }

    private static string Read(StreamReader reader,NetworkStream stream,out Envelope envelope)
    {
        string line=reader.ReadLine(); if(line==null) throw new IOException("Gate disconnected");
        envelope=JsonUtility.FromJson<Envelope>(line);
        if(envelope.msgId=="error") throw new InvalidOperationException(line);
        if(envelope.reliableMessageId>0) Send(stream,JsonUtility.ToJson(new Ack {reliableMessageId=envelope.reliableMessageId}));
        return line;
    }

    private static void Send(NetworkStream stream,string json)
    { byte[] bytes=Encoding.UTF8.GetBytes(json+"\n"); stream.Write(bytes,0,bytes.Length); }

    private static MonsterInspectResponse Sample() => new MonsterInspectResponse {
        monster=new MonsterInspectionAttributes {name="探查测试",level=2,hp=100,maxHp=100,attack=17,defense=9,magicAttack=13,magicDefense=8,damageType="physical"},
        dropDescription="青岳系列装备：80%\n灵石：100%\n<b>原样显示</b>"+string.Concat(Enumerable.Repeat("\n材料：15%",20))};

    private static void VerifyGenerationSelection(Scene scene)
    {
        var go=new GameObject("inspection-generation-fixture") {hideFlags=HideFlags.HideAndDontSave};
        var selecting=new GameObject("inspection-selector-fixture") {hideFlags=HideFlags.HideAndDontSave};
        SceneManager.MoveGameObjectToScene(go,scene);
        SceneManager.MoveGameObjectToScene(selecting,scene);
        try
        {
            go.AddComponent<MonsterViewRoot>(); var view=go.AddComponent<MonsterNetworkView>();
            view.Initialize(new MonsterViewState {entityId="A",hp=100,maxHp=100,rotation=Quaternion.identity});
            Invoke(view,"BindSpawnGeneration",5L);
            var target=new CombatTargetSelection("monster","A",go.transform,5);
            Check(ValidTarget(target),"selected monster binds to its authoritative life");
            var controller=selecting.AddComponent<MonsterTargetingController>();
            Invoke(controller,"ConfirmCombatTarget",target);
            long before=Revision(controller);
            controller.ClearTarget(); Invoke(controller,"ConfirmCombatTarget",target);
            Check(Revision(controller)>before,"deselect/reselect changes selection identity");
            Invoke(view,"BindSpawnGeneration",6L);
            Check(!ValidTarget(target) && !controller.CurrentTarget.IsValid,"same model and ID with a new life invalidates old selection");
            Check(ValidTarget(new CombatTargetSelection("monster","A",go.transform,6)),"new life can be selected afresh");
            view.ResetView();
            Check(!ValidTarget(new CombatTargetSelection("monster","A",go.transform,6)),"pooled reset invalidates old target");
        }
        finally { UnityEngine.Object.DestroyImmediate(go); UnityEngine.Object.DestroyImmediate(selecting); }
    }

    private static bool ValidTarget(CombatTargetSelection target) => (bool)typeof(MonsterTargetingController)
        .GetMethod("IsValidTarget",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{target});
    private static long Revision(MonsterTargetingController target) => (long)typeof(MonsterTargetingController)
        .GetProperty("SelectionRevision",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(target);
    private static void Invoke(object target,string name,params object[] args) => target.GetType()
        .GetMethod(name,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic).Invoke(target,args);
    private static T Reference<T>(Component target,string name) where T:UnityEngine.Object
    {
        var value=new SerializedObject(target).FindProperty(name)?.objectReferenceValue as T;
        Check(value!=null,"bound "+name); return value;
    }
    private static void Check(bool value,string message) { if(!value) throw new InvalidOperationException(message); Checks.Add(message); }
}

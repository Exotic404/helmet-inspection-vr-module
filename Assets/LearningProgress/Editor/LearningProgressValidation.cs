using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Upraise.Learning;
using Object=UnityEngine.Object;

// Isolated test learner. Exercises existing scenes in Play mode, never saves scene changes.
namespace Upraise.Learning.Editor
{
    [InitializeOnLoad]
    public static class LearningProgressValidation
    {
        const string Pending="Upraise.CheckpointTest";
        const BindingFlags Flags=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
        static double readyAt;
        static LearningProgressValidation(){if(SessionState.GetBool(Pending,false))EditorApplication.playModeStateChanged+=OnState;}
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Identity(){if(SessionState.GetBool(Pending,false))LearningSession.ConfigureIdentity("validation-"+Guid.NewGuid().ToString("N"),"checkpoint-validation");}
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void HeadlessCameras()
        {if(Application.isBatchMode && SessionState.GetBool(Pending,false))foreach(var camera in Object.FindObjectsByType<Camera>(FindObjectsSortMode.None))camera.enabled=false;}
        public static void Run()
        {
            var scene=new[]{"PrintReadyGeometry/Scenes/PrintReadyGeometry","ReferenceMarkerPlacement/Scenes/ReferenceMarkerPlacement","SurfacePreparation/Scenes/SurfacePreparation","InteractiveToleranceTesting/Scenes/InteractiveToleranceTesting","ImmersiveMeshSurgery/Scenes/ImmersiveMeshSurgery","HelmetInspection/Scenes/HelmetDefectInspection"}
                .Select(p=>"Assets/"+p+".unity").First(File.Exists);
            EditorSceneManager.OpenScene(scene);
            SessionState.SetString(Pending+".PreviousScene",AssetDatabase.GetAssetPath(EditorSceneManager.playModeStartScene));
            EditorSceneManager.playModeStartScene=AssetDatabase.LoadAssetAtPath<SceneAsset>(scene);
            SessionState.SetBool(Pending,true);EditorApplication.playModeStateChanged+=OnState;EditorApplication.isPlaying=true;
        }
        static void OnState(PlayModeStateChange state)
        {if(state==PlayModeStateChange.EnteredPlayMode){readyAt=EditorApplication.timeSinceStartup+2;EditorApplication.update+=Check;}}
        static object Get(object obj,string name)=>obj.GetType().GetField(name,Flags)?.GetValue(obj)??obj.GetType().GetProperty(name,Flags)?.GetValue(obj);
        static void Set(object obj,string name,object value){var f=obj.GetType().GetField(name,Flags);if(f!=null)f.SetValue(obj,value);else obj.GetType().GetProperty(name,Flags).SetValue(obj,value);}
        static object Call(object obj,string name,params object[] args)=>obj.GetType().GetMethod(name,Flags).Invoke(obj,args);
        static void Phase(object obj,string name,string phase)
        {var m=obj.GetType().GetMethod(name,Flags);m.Invoke(obj,new[]{Enum.Parse(m.GetParameters()[0].ParameterType,phase)});}
        static void Require(bool value,string reason){if(!value)throw new InvalidOperationException("[Learning checkpoint] "+reason);}
        static void Check()
        {
            if(EditorApplication.timeSinceStartup<readyAt)return;
            EditorApplication.update-=Check;int exit=0;
            try
            {
                var lesson=Object.FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None).OfType<ILearningCheckpoint>().Single();
                Require(LearningSession.LearnerId.StartsWith("validation-"),"isolated learner identity");
                Require(lesson.RestoreCheckpoint(lesson.CaptureCheckpoint()),"intro can round-trip");
                Seed(lesson);
                string json=lesson.CaptureCheckpoint();float percentage=lesson.ProgressPercent;
                Require(percentage>0 && percentage<100,"meaningful partial progress");
                var exported=LearningSession.ExportCurrent();
                Require(exported.moduleId==lesson.ModuleId && exported.completionStatus=="in_progress" && exported.progressPercent>0,"export progress semantics");
                string attempt=exported.attemptId;
                Call(lesson,lesson.ModuleId=="VR-B2" || lesson.ModuleId=="VR-B3"?"ResetSession":"ResetTraining");
                Require(!lesson.LearningStarted && lesson.ProgressPercent==0,"reset clears current work");
                Require(LearningSession.ExportCurrent().attemptId!=attempt,"reset creates new attempt");
                Require(lesson.RestoreCheckpoint(json),"partial checkpoint accepted");
                Require(Mathf.Abs(lesson.ProgressPercent-percentage)<.001f,"percentage restored");
                Require(lesson.CaptureCheckpoint()==json,"actual lesson state survives reset/restore");
                var saved=LearningSession.ExportCurrent();
                Require(LearningStore.Load(lesson.ModuleId,LearningSession.LearnerId,LearningSession.ActivityId)?.checkpointJson==json,"durable checkpoint matches");
                Require(LearningStore.Load(lesson.ModuleId,"different-learner",LearningSession.ActivityId)==null,"learner isolation");
                Require(LearningStore.Load(lesson.ModuleId,LearningSession.LearnerId,"different-course")==null,"activity isolation");
                var path=Directory.GetFiles(LearningStore.Root,"*.json").Single(p=>File.ReadAllText(p).Contains(saved.attemptId));
                LearningSession.ExportCurrent(); // Ensure same-state backup exists.
                File.WriteAllText(path,"interrupted write");
                Require(LearningStore.Load(lesson.ModuleId,LearningSession.LearnerId,LearningSession.ActivityId)?.checkpointJson==json,"corrupt primary falls back to backup");
                LearningSession.ExportCurrent();
                if(lesson.ModuleId=="VR-A2")Require((bool)Get(Get(lesson,"Model"),"CanUndo"),"repair Undo survives resume");
                if(lesson.ModuleId=="VR-A1")HelmetInspection.Editor.CapturePracticeValidation.Check((HelmetInspection.TrainingSessionController)lesson);
                Debug.Log("[Learning checkpoint] PASS "+lesson.ModuleId+": actual partial state round-trip, percentage, attempt reset, durable export, learner/course isolation and backup recovery. No APK built.");
            }
            catch(Exception e){Debug.LogException(e);exit=1;}
            finally{SessionState.SetBool(Pending,false);EditorSceneManager.playModeStartScene=AssetDatabase.LoadAssetAtPath<SceneAsset>(SessionState.GetString(Pending+".PreviousScene",""));EditorApplication.Exit(exit);}
        }
        static void Seed(ILearningCheckpoint lesson)
        {
            switch(lesson.ModuleId)
            {
                case "VR-A1":
                    Call(lesson,"BeginTraining");
                    var hotspots=(IList)Get(lesson,"hotspots");
                    for(int i=0;i<3;i++)Require((bool)Call(lesson,"RegisterDefect",(int)Get(hotspots[i],"DefectIndex"),hotspots[i]),"finding registered");
                    break;
                case "VR-A2":
                    Call(lesson,"BeginTraining");var model=Get(lesson,"Model");
                    var defects=(IEnumerable)Get(model,"SeededDefects");
                    var hole=defects.Cast<object>().First(d=>Get(d,"Kind").ToString()=="Hole");
                    object[] repair={Get(hole,"Id"),"Bridge",null};Require((bool)Call(model,"Repair",repair),"real geometry repair");
                    Phase(lesson,"ChangePhase","Repair");break;
                case "VR-A3":
                    Call(lesson,"BeginTraining");var parts=(Array)Get(lesson,"parts");
                    var fitType=lesson.GetType().GetMethod("Classify",Flags).GetParameters()[0].ParameterType;
                    Call(lesson,"OnPressed",parts.GetValue(3),Enum.Parse(fitType,"Snaps"));Call(lesson,"Classify",Enum.Parse(fitType,"Snaps"));
                    Call(lesson,"OnPressed",parts.GetValue(0),Enum.Parse(fitType,"Jams"));break;
                case "VR-B1":
                    Call(lesson,"BeginTraining");var target=Get(lesson,"CurrentTarget");Call(target,"CaptureBaseline",Vector3.forward);
                    Phase(lesson,"ChangePhase","Coat");
                    var centers=(Vector3[])Get(target,"centers");var normals=(Vector3[])Get(target,"normals");var t=((MonoBehaviour)target).transform;
                    Require((bool)Call(target,"Spray",t.TransformPoint(centers[0])+t.TransformDirection(normals[0])*.25f,-t.TransformDirection(normals[0]),.8f),"actual coating applied");
                    Call(target,"CapturePrepared");Set(lesson,"Report",Call(target,"Evaluate"));break;
                case "VR-B2":
                    Call(lesson,"Begin");var panel=Get(lesson,"panel");var pt=((MonoBehaviour)panel).transform;var b=(Bounds)Get(panel,"Bounds");
                    for(int z=0;z<3;z++)for(int x=0;x<5;x++)
                    {
                        var p=new Vector3(Mathf.Lerp(b.min.x+.05f,b.max.x-.05f,x/4f),b.max.y,Mathf.Lerp(b.min.z+.05f,b.max.z-.05f,z/2f));
                        object[] args={new Ray(pt.TransformPoint(p)+pt.up*.5f,-pt.up),null};Require((bool)Call(panel,"PlaceOrRemove",args),"marker placed");
                    }
                    Call(panel,"EvaluateAll");var reports=(Array)Get(panel,"SampleReports");int valid=Enumerable.Range(0,reports.Length).First(i=>(bool)Get(reports.GetValue(i),"Valid"));
                    ((bool[])Get(lesson,"captured"))[valid]=true;Set(lesson,"capturedCount",1);Set(lesson,"phase",Enum.Parse(Get(lesson,"phase").GetType(),"Working"));
                    Set(lesson,"feedback","Progress restored. Continue with steady, overlapping passes.");break;
                case "VR-B3":
                    Call(lesson,"Begin");Set(lesson,"guidedStep",2);Call(lesson,"BeginGuidedStep",false);
                    var audit=Get(lesson,"reference");Call(Get(audit,"findings"),"Add",0);Call(Get(audit,"findings"),"Add",3);
                    Set(lesson,"awaitingAnswer",true);Set(lesson,"choiceA",1);Set(lesson,"choiceB",0);Call(lesson,"Refresh");break;
            }
        }
    }
}

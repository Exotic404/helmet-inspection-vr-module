using System;
using System.Reflection;
using UnityEngine;
namespace HelmetInspection.Editor
{
    public static class CapturePracticeValidation
    {
        const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
        static void Require(bool ok,string message){if(!ok)throw new Exception("Capture practice: "+message);}
        // The helmet collides as a box. Capture must measure on the visible shell: a ray through an empty
        // corner of the box is not "on the helmet", and a ray at the middle meets the shell, not the box face.
        static void CheckShell(Transform helmet)
        {
            Require(helmet!=null,"inspected helmet assigned");
            var shell=HelmetShellRaycast.FindShell(helmet);
            Require(shell!=null && shell.sharedMesh!=null && shell.sharedMesh.isReadable,"readable shell mesh found on the inspected helmet");
            var box=helmet.GetComponentInChildren<BoxCollider>();
            Require(box!=null,"inspected helmet keeps its box collider");
            Physics.SyncTransforms();
            var b=box.bounds;var origin=b.center-helmet.forward*(b.extents.magnitude+.30f);
            var toCentre=(b.center-origin).normalized;
            Require(box.Raycast(new Ray(origin,toCentre),out var boxHit,2f),"box collider in front of the helmet");
            Require(HelmetShellRaycast.Raycast(shell,origin,toCentre,2f,out _,out _,out var shellDistance),"ray at the helmet centre meets the shell");
            Require(shellDistance>=boxHit.distance-.001f,"shell lies inside its collision box");
            // a corner of the (possibly rotated) collision box itself
            var boxCentre=box.transform.TransformPoint(box.center);
            var corner=box.transform.TransformPoint(box.center+Vector3.Scale(box.size*.5f,new Vector3(.96f,.96f,-.96f)));
            var outward=(corner-boxCentre).normalized;var cornerOrigin=corner+outward*.30f;
            Require(box.Raycast(new Ray(cornerOrigin,-outward),out _,.31f),"ray into the box corner hits the collision box");
            Require(!HelmetShellRaycast.Raycast(shell,cornerOrigin,-outward,.30f,out _,out _,out _),"empty box corner is not counted as helmet surface");
            Debug.Log($"[Capture practice] shell measured {shellDistance*100:0.0} cm vs box face {boxHit.distance*100:0.0} cm at the centre; empty corner ignored.");
        }

        public static void Check(TrainingSessionController lesson)
        {
            var helmetField=typeof(TrainingSessionController).GetField("inspectedHelmet",Flags);
            var original=helmetField.GetValue(lesson);
            CheckShell((Transform)original);
            var shell=GameObject.CreatePrimitive(PrimitiveType.Cube);shell.transform.position=new Vector3(30,2,30);shell.transform.localScale=new Vector3(.8f,.8f,.1f);
            var tip=new GameObject("Validation scanner tip");
            try
            {
                lesson.ResetTraining();lesson.BeginTraining();
                helmetField.SetValue(lesson,shell.transform);
                typeof(TrainingSessionController).GetMethod("BeginCapturePractice",Flags).Invoke(lesson,null);
                Physics.SyncTransforms();
                void Sample(float x,float distance,int frames){tip.transform.position=shell.transform.position+new Vector3(x,0,-.05f-distance);tip.transform.rotation=Quaternion.identity;for(int i=0;i<frames;i++)lesson.SampleCapture(tip.transform,true,.02f);}
                int Stage(){var state=typeof(TrainingSessionController).GetField("capture",Flags).GetValue(lesson);return (int)state.GetType().GetField("stage").GetValue(state);}
                Sample(0,.1f,100);Require(Stage()==1,"close range must not finish sweep");
                for(int step=0;step<140 && Stage()==1;step++)Sample(-.15f+step*.003f,.3f,1);
                Require(Stage()==2,"connected, steady in-band sweep should record twelve samples");
                string partial=lesson.CaptureCheckpoint();Require(lesson.RestoreCheckpoint(partial),"capture samples resume");Require(Stage()==2,"capture phase resumes");
                tip.transform.rotation=Quaternion.Euler(0,180,0);for(int i=0;i<55;i++)lesson.SampleCapture(tip.transform,true,.02f);
                Require(Stage()==3,"intentional tracking loss");Sample(-.15f,.3f,60);Require(Stage()==4,"known surface recovery");
                Sample(.3f,.3f,70);Require(!lesson.IsComplete,"unknown area must not close loop");Sample(-.15f,.3f,70);Require(lesson.IsComplete,"return to start closes loop");
                lesson.ResetTraining();Require(!lesson.CapturePracticeActive && lesson.ProgressPercent==0,"reset clears capture progress");
                Debug.Log("[Capture practice] PASS distance, connected sweep, loss, recovery, loop return and reset. Physics configuration unchanged.");
            }
            finally {helmetField.SetValue(lesson,original);UnityEngine.Object.DestroyImmediate(tip);UnityEngine.Object.DestroyImmediate(shell);lesson.ResetTraining();}
        }
    }
}

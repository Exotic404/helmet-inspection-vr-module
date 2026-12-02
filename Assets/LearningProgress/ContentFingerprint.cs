using System.IO;
using System.Security.Cryptography;
using UnityEngine;

namespace Upraise.Learning
{
    public static class ContentFingerprint
    {
        // Compute once from source assets, never from the learner's mutable working meshes.
        public static string Of(string version, params Mesh[] meshes)
        {
            using(var sha=SHA256.Create())
            using(var data=new MemoryStream())
            {
                using(var writer=new BinaryWriter(data,System.Text.Encoding.UTF8,true))
                {
                    writer.Write(version);
                    foreach(var mesh in meshes)
                    {
                        writer.Write(mesh!=null);
                        if(mesh==null)continue;
                        var vertices=mesh.vertices;var triangles=mesh.triangles;
                        writer.Write(vertices.Length);writer.Write(triangles.Length);
                        foreach(var p in vertices){writer.Write(p.x);writer.Write(p.y);writer.Write(p.z);}
                        foreach(var i in triangles)writer.Write(i);
                    }
                }
                return version+"-"+System.BitConverter.ToString(sha.ComputeHash(data.ToArray())).Replace("-","").ToLowerInvariant();
            }
        }
    }
}

using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using System.Text;

namespace BlurViewer;

internal sealed record CarMesh(string Name, int Material, Vector3[] Positions, Vector2[]? UV, int[] Indices, Vector3[] Normals, CarMaterial Surface);
internal sealed record CarGeometry(List<CarMesh> Meshes, int Lod)
{
    public int TriangleCount => Meshes.Sum(m => m.Indices.Length / 3);
    // ExportObj (the old OBJ writer) moved to _old\CarGeometryObj.cs: the viewer exports through the common base.
}

// Experimental reader: validated on audi_s3_stock, rejects unsupported declarations/ranges.
internal sealed class BlurGeometry
{
    private readonly byte[] data;
    private int U(int p) => checked((int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(p,4)));
    private int S(int p) => BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(p,2));
    private float F(int p) => BinaryPrimitives.ReadSingleBigEndian(data.AsSpan(p,4));
    private static float FB(byte[] b,int p) => BinaryPrimitives.ReadSingleBigEndian(b.AsSpan(p,4));
    private static float H(byte[] b,int p) => (float)BitConverter.UInt16BitsToHalf(BinaryPrimitives.ReadUInt16BigEndian(b.AsSpan(p,2)));
    private bool Ar(int p, byte version = 0) => p >= 0 && p+4 <= data.Length && data[p]==65 && data[p+1]==82 && data[p+2]==0 && data[p+3]==version;
    private sealed record Attribute(int Offset,int Type,int Semantic,int Index);
    private sealed record Stream(BlurModelInspector.VertexStream Header,byte[] Bytes);
    private readonly List<Stream> vertices = [];
    private readonly List<byte[]> faces = [];
    private readonly List<Attribute[]> definitions = [];
    private readonly Dictionary<int,(string Name, Matrix4x4 Matrix)> elements = [];
    private readonly List<int> meshes = [];
    private CarMaterials? materials;
    private readonly string path;
    private readonly string[] shaderNames;

    public BlurGeometry(string path)
    {
        data=File.ReadAllBytes(path);
        var scene=TaggedContainer.FindRecord(path,"Scene");
        int p=scene.PayloadOffset+64, count=U(p); p+=4+count*8+64;
        count=U(p); p+=4+count+24;
        count=U(p); p+=4;
        if(count is <1 or >128) throw new InvalidDataException("Vertex definitions non supportate.");
        for(int i=0;i<count;i++)
        {
            int n=U(p+4); p+=8;
            if(n is <1 or >64) throw new InvalidDataException("Dichiarazione vertex non valida.");
            var attrs=new List<Attribute>();
            for(int j=0;j<n;j++,p+=21)
                if(S(p+4)==0) attrs.Add(new(S(p+6),U(p+8),U(p+16),data[p+20]));
            definitions.Add(attrs.ToArray());
        }
        int fxCount=U(p+4), fxCursor=p+8;
        var shaderList=new List<string>();
        for(int i=0;i<fxCount;i++) {int length=U(fxCursor+8);shaderList.Add(Encoding.ASCII.GetString(data,fxCursor+12,length));fxCursor+=12+length;}
        this.path=path; shaderNames=shaderList.ToArray();
        int lastEnd=p;
        for(int o=p;o+25<=scene.End;o++)
        {
            if(data[o]!=2 || !Ar(o+1,1)) continue;
            if(Ar(o+5) && BlurModelInspector.TryReadVertexStream(data,o,scene.End,out var vs))
            {
                var blob=Decode(vs.AfterHeaderOffset,vs.ByteLength);
                vertices.Add(new(vs,blob.Bytes)); lastEnd=Math.Max(lastEnd,blob.End); o=blob.End-1;
            }
            else if(BlurModelInspector.TryReadFaceStream(data,o,scene.End,out var fs))
            {
                var blob=Decode(fs.AfterHeaderOffset,fs.ByteLength);
                faces.Add(blob.Bytes); lastEnd=Math.Max(lastEnd,blob.End); o=blob.End-1;
            }
        }
        if(vertices.Count==0 || faces.Count==0) throw new InvalidDataException("Buffer geometrici mancanti.");
        for(int o=lastEnd+4;o+84<scene.End;o++)
        {
            if(!Ar(o,1)) continue;
            int n=U(o-4); if(n is <1 or >10000) continue;
            var found=new List<int>(); int q=o;
            for(int i=0;i<n && q+172<=scene.End;i++)
            {
                if(!Ar(q,1) || !Ar(q+24) || !Ar(q+76) || U(q+80)!=4 || U(q+8)>=definitions.Count || U(q+12)>1 || U(q+16)>=faces.Count) break;
                int bindings=U(q+168); if(bindings is <1 or >16) break;
                found.Add(q); q+=172+bindings*32;
            }
            if(found.Count==n) { meshes.AddRange(found); break; }
        }
        if(meshes.Count==0) throw new InvalidDataException("Tabella mesh non riconosciuta.");
        var strings=TaggedContainer.FindRecord(path,"StrTab");
        p=strings.PayloadOffset; count=U(p); int text=p+4+(count+1)*4;
        var names=new List<string>();
        for(int i=0;i<count;i++)
        {
            int start=text+U(p+4+i*4), end=Array.IndexOf(data,(byte)0,start);
            if(end<start || end>strings.End) throw new InvalidDataException("String table non valida.");
            names.Add(Encoding.UTF8.GetString(data,start,end-start));
        }
        var el=TaggedContainer.FindRecord(path,"Element");
        // Element records are grouped by model (first word). Cars: model 0 = main vehicle (damage/attachment models are
        // separate). Wheel models (\models\vehicles\wheels\): model 0 is an empty root, the rim lives in model 1.
        // Use the first model whose elements cover every mesh record.
        var byModel=new SortedDictionary<int,Dictionary<int,(string,Matrix4x4)>>();
        for(p=el.PayloadOffset;p+104<=el.End;p+=104)
        {
            var m=new Matrix4x4(F(p+4),F(p+8),F(p+12),0,F(p+16),F(p+20),F(p+24),0,F(p+28),F(p+32),F(p+36),0,F(p+40),F(p+44),F(p+48),1);
            if(!byModel.TryGetValue(U(p),out var set)) byModel[U(p)]=set=[];
            set.TryAdd(U(p+80),(names[U(p+76)],m));
        }
        var chosen=byModel.Values.FirstOrDefault(set=>meshes.All(q=>set.ContainsKey(S(q+22)))) ?? byModel.Values.First();
        foreach(var (k,v) in chosen) elements[k]=v;
    }

    private (byte[] Bytes,int End) Decode(int p,int expected)
    {
        // Type 0 = stored: 13-byte header (type, 01, two zero words), then the raw buffer.
        if(U(p)==0 && data[p+4]==1 && U(p+5)==0 && U(p+9)==0 && p+13+expected<=data.Length)
            return(data.AsSpan(p+13,expected).ToArray(),p+13+expected);
        if(U(p)!=2 || data[p+4]!=1) throw new InvalidDataException($"Compressione stream non supportata @0x{p:X} (attesi {expected}): {Convert.ToHexString(data.AsSpan(p,Math.Min(48,data.Length-p)))}");
        int n=U(p+5); p+=9;
        if(n is <1 or >4096) throw new InvalidDataException("Numero blocchi LZX non valido.");
        var chunks=new List<(byte[] Packed,int ExpectedSize)>();
        for(int i=0;i<n;i++)
        {
            int size=U(p), packed=U(p+4); p+=8;
            int start=-1;
            for(int q=p;q<=p+36 && q<=data.Length-packed;q++)
                if((data[q]!=0 || data[q+1]!=0) && CabinetLzx.IsFrameSequence(data.AsSpan(q,packed).ToArray(),size)) { start=q; break; }
            if(start<0) throw new InvalidDataException("Frame LZX non trovato.");
            chunks.Add((data.AsSpan(start,packed).ToArray(),size)); p=start+packed;
        }
        byte[] result=CabinetLzx.DecompressChunks(chunks).SelectMany(x=>x).ToArray();
        if(result.Length!=expected) throw new InvalidDataException($"Stream: {result.Length} byte, attesi {expected}.");
        return(result,p);
    }

    // Mesh word +12 is the topology (0 = triangle list, 1 = strip). Each model has one index buffer per
    // topology, but their order in the file varies (Audi TT: strips first; Foose 69: lists first), and the
    // word at +16 does not follow the file order. Pick, per topology, the buffer that holds every range and
    // index of every mesh of that topology in all four LODs; refuse the model if that is not exactly one.
    private readonly Dictionary<int,int> faceStreamByTopology=[];
    private int FaceStream(int topology)
    {
        if(faceStreamByTopology.TryGetValue(topology,out int known)) return known;
        var users=meshes.Where(m=>U(m+12)==topology).ToList();
        var fits=Enumerable.Range(0,faces.Count).Where(f=>users.All(m=>Enumerable.Range(0,4).All(l=>
        {
            int q=m+84+l*20, start=U(q+4), count=U(q+8), vstart=U(q+12), vcount=U(q+16);
            if(count==0) return true;
            if((long)(start+count)*2>faces[f].Length) return false;
            for(int i=0;i<count;i++)
            {
                int raw=BinaryPrimitives.ReadUInt16BigEndian(faces[f].AsSpan((start+i)*2,2));
                if(raw!=65535 && (raw<vstart || raw>=vstart+vcount)) return false;
            }
            return true;
        }))).ToList();
        if(fits.Count==0) throw new InvalidDataException($"Nessun buffer indici valido per la topologia {topology}.");
        // Several fits (tiny models): keep the buffer the other topology does not claim.
        int chosen=fits.Count==1 ? fits[0] : fits.FirstOrDefault(f=>!faceStreamByTopology.ContainsValue(f),fits[0]);
        return faceStreamByTopology[topology]=chosen;
    }

    /// <summary>Per mesh record: part name, fx index and the value-pool entries its bindings point at (last word of each 32-byte binding).</summary>
    internal List<(string Part,int Fx,int[] Pool)> MeshBindings()=>meshes.Select(m=>(elements.TryGetValue(S(m+22),out var e)?e.Name:"?",U(m+4),Enumerable.Range(0,U(m+168)).Select(b=>U(m+172+b*32+24)).ToArray())).ToList();
    public CarGeometry GetLod(int lod)
    {
        var list=BuildLod(lod,Materials().Resolve).Select(x=>x.Mesh).ToList();
        if(Wheel!=null) list.AddRange(Rims(lod));
        return new(list,lod);
    }

    /// <summary>Car model plus its rim model from the "wheels" folder beside it (as in root.pak), when there is one.</summary>
    public static BlurGeometry OpenWithWheels(string path)
    {
        var g=new BlurGeometry(path);
        string dir=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!,"wheels");
        if(Directory.Exists(dir))
        {
            var files=Directory.GetFiles(dir,"*.model");
            string? w=WheelModelName(Path.GetFileNameWithoutExtension(path),files.Select(f=>Path.GetFileNameWithoutExtension(f)!));
            if(w!=null) try { g.Wheel=new BlurGeometry(Path.Combine(dir,w+".model")); } catch(Exception) { }
        }
        return g;
    }

    /// <summary>Rim model (\models\vehicles\wheels\...), placed on the car's e_wheel_* elements; null = no rims.</summary>
    public BlurGeometry? Wheel { get; set; }

    /// <summary>Rim model of a car: the one whose name shares the longest prefix with the car name
    /// (corvette_zr1_stock_talon → corvette_zr1_stock, foose_stallion_stock_khan → foose_stallion); ties → *_stock.</summary>
    public static string? WheelModelName(string car,IEnumerable<string> wheelNames)
    {
        static int Common(string a,string b){int n=0;while(n<a.Length && n<b.Length && char.ToLowerInvariant(a[n])==char.ToLowerInvariant(b[n]))n++;return n;}
        string make=car.Split('_')[0];
        return wheelNames.Where(w=>w.StartsWith(make+"_",StringComparison.OrdinalIgnoreCase))
            .Select(w=>(w,n:Common(car,w)+(car.Equals(w,StringComparison.OrdinalIgnoreCase)?1000:0),stock:w.EndsWith("_stock",StringComparison.OrdinalIgnoreCase)))
            .Where(x=>x.n>make.Length+2)
            .OrderByDescending(x=>x.n).ThenByDescending(x=>x.stock).ThenBy(x=>x.w.Length).Select(x=>x.w).FirstOrDefault();
    }

    /// <summary>The rim meshes of <see cref="Wheel"/> on every e_wheel_* element. The rim is modelled for the game's
    /// right side (+X, face outwards); on the left side (-X) it is mirrored. The motion-blur disc (alloyblur) is
    /// left out: the game shows it only at speed.</summary>
    private IEnumerable<CarMesh> Rims(int lod)
    {
        var rim=Wheel!.GetLodNoRims(Math.Min(lod,3)).Where(m=>!m.Name.Contains("alloyblur",StringComparison.OrdinalIgnoreCase)).ToList();
        if(rim.Count==0) rim=Wheel.GetLodNoRims(0).Where(m=>!m.Name.Contains("alloyblur",StringComparison.OrdinalIgnoreCase)).ToList();
        // The rim model is authored at one size (radius ~0.49) and the game scales it to the car: fit it to the car's
        // own e_alloyRim_<side> mesh (radius in Y/Z, outer face in X); without one, to 80 % of the tyre radius.
        var carMeshes=GetLodNoRims(0);
        (Vector3 Min,Vector3 Max) Box(IEnumerable<Vector3> ps){var a=new Vector3(float.MaxValue);var b=new Vector3(float.MinValue);foreach(var p in ps){a=Vector3.Min(a,p);b=Vector3.Max(b,p);}return(a,b);}
        var rimBox=Box(rim.SelectMany(m=>m.Positions.Select(p=>p with{X=-p.X}))); // game space, right side
        float rimRadius=Math.Max(rimBox.Max.Y-rimBox.Min.Y,rimBox.Max.Z-rimBox.Min.Z)/2;
        foreach(var (name,mount) in elements.Values.Where(e=>e.Name.StartsWith("e_wheel_",StringComparison.OrdinalIgnoreCase)).OrderBy(e=>e.Name))
        {
            bool left=mount.Translation.X<0;
            string side=name.Substring(8);
            var own=carMeshes.Where(m=>m.Name.StartsWith("e_alloyRim_"+side,StringComparison.OrdinalIgnoreCase)).SelectMany(m=>m.Positions.Select(p=>p with{X=-p.X})).ToList();
            var tyre=carMeshes.Where(m=>m.Name.StartsWith("e_Tyre_"+side,StringComparison.OrdinalIgnoreCase)).SelectMany(m=>m.Positions.Select(p=>p with{X=-p.X})).ToList();
            float scale=1, outer=float.NaN;
            if(own.Count>0){var b=Box(own);scale=Math.Max(b.Max.Y-b.Min.Y,b.Max.Z-b.Min.Z)/2/rimRadius;outer=left?b.Min.X:b.Max.X;}
            else if(tyre.Count>0){var b=Box(tyre);scale=0.8f*Math.Max(b.Max.Y-b.Min.Y,b.Max.Z-b.Min.Z)/2/rimRadius;}
            // X shift so the rim's outer face sits on the car rim's outer face
            float shift=0;
            if(!float.IsNaN(outer)){float face=Vector3.Transform(new Vector3(rimBox.Max.X*scale,0,0),mount).X;if(left)face=Vector3.Transform(new Vector3(-rimBox.Max.X*scale,0,0),mount).X;shift=outer-face;}
            foreach(var m in rim)
            {
                // meshes come out mirrored in X (viewer space): back to game space, mount, mirror again
                var pos=new Vector3[m.Positions.Length]; var nrm=new Vector3[m.Normals.Length];
                for(int i=0;i<pos.Length;i++)
                {
                    var p=m.Positions[i]; p.X=-p.X; if(left)p.X=-p.X;
                    p=Vector3.Transform(p*scale,mount); p.X+=shift; p.X=-p.X; pos[i]=p;
                    var n=m.Normals[i]; n.X=-n.X; if(left)n.X=-n.X;
                    n=Vector3.TransformNormal(n,mount); n.X=-n.X; nrm[i]=n.LengthSquared()>1e-10f?Vector3.Normalize(n):Vector3.UnitY;
                }
                var idx=(int[])m.Indices.Clone();
                for(int i=0;i<idx.Length;i+=3){int a0=idx[i],b0=idx[i+1],c0=idx[i+2];if(Vector3.Dot(Vector3.Cross(pos[b0]-pos[a0],pos[c0]-pos[a0]),nrm[a0]+nrm[b0]+nrm[c0])<0)(idx[i+1],idx[i+2])=(idx[i+2],idx[i+1]);}
                yield return m with { Name=$"rim_{side}_{m.Name}", Positions=pos, Normals=nrm, Indices=idx };
            }
        }
    }

    private List<CarMesh> GetLodNoRims(int lod)=>BuildLod(lod,Materials().Resolve).Select(x=>x.Mesh).ToList();

    /// <summary>Preview materials (built once, from LOD 0 UVs and normals); Report lists slot → texture choices.</summary>
    internal CarMaterials Materials()=>materials??=new CarMaterials(path,data,shaderNames,MeshBindings(),BuildLod(0,(_,fx,_)=>new CarMaterial("tmp",Vector4.One,0,1)));

    private List<(int Index,CarMesh Mesh)> BuildLod(int lod,Func<int,int,string,CarMaterial> resolve)
    {
        if(lod is <0 or >3) throw new ArgumentOutOfRangeException(nameof(lod));
        var result=new List<(int Index,CarMesh Mesh)>();
        double normalScore=0;int normalSamples=0;
        if(Environment.GetEnvironmentVariable("BLUR_BIND_DIAG")=="1")
            foreach(int m in meshes)
            {
                int nb=U(m+168);
                Console.WriteLine($"m@0x{m:X} mat {U(m+4)} el {S(m+22)} {(elements.TryGetValue(S(m+22),out var e0)?e0.Name:"?")} mud {U(m+28)},{U(m+32)},{U(m+40)},{U(m+44)} nb {nb}");
                for(int b=0;b<nb;b++) Console.WriteLine("   "+Convert.ToHexString(data.AsSpan(m+172+b*32,32)));
            }
        for(int mi=0;mi<meshes.Count;mi++)
        {
            int p=meshes[mi];
            var attrs=definitions[U(p+8)];
            var matches=vertices.Where(v=>v.Header.Types.SequenceEqual(attrs.Select(a=>a.Type)) && v.Header.AttributeOffsets.SequenceEqual(attrs.Select(a=>a.Offset))).ToArray();
            if(matches.Length!=1) throw new InvalidDataException("Associazione vertex stream ambigua.");
            var stream=matches[0]; var pos=attrs.Single(a=>a.Semantic==0);
            // 0x9 = 4 halves (8 bytes), 0x8 = 2 halves (4 bytes), 0x6 = 3 floats (12 bytes).
            var uv=attrs.FirstOrDefault(a=>a.Semantic==5 && a.Index==0 && a.Type is 8 or 9);
            if(pos.Type is not (9 or 6)) throw new InvalidDataException($"Formato posizione non supportato: 0x{pos.Type:X}.");
            int q=p+84+lod*20, faceStart=U(q+4),faceCount=U(q+8),vertexStart=U(q+12),vertexCount=U(q+16);
            if(faceCount==0 || vertexCount==0) continue;
            int byteBase=U(p+184); // first binding's byte offset
            if(byteBase%stream.Header.Stride!=0) throw new InvalidDataException("Offset vertex non allineato.");
            int first=byteBase/stream.Header.Stride+vertexStart;
            if(first<0 || first+vertexCount>stream.Header.VertexCount) throw new InvalidDataException("Range vertex fuori buffer.");
            int element=S(p+22);
            if(!elements.TryGetValue(element,out var el)) throw new InvalidDataException("Elemento mesh sconosciuto.");
            var positions=new Vector3[vertexCount]; var tex=uv==null?null:new Vector2[vertexCount];
            for(int i=0;i<vertexCount;i++)
            {
                int off=(first+i)*stream.Header.Stride;
                var v=pos.Type==6
                    ? new Vector3(FB(stream.Bytes,off+pos.Offset),FB(stream.Bytes,off+pos.Offset+4),FB(stream.Bytes,off+pos.Offset+8))
                    : new Vector3(H(stream.Bytes,off+pos.Offset),H(stream.Bytes,off+pos.Offset+2),H(stream.Bytes,off+pos.Offset+4));
                if(i<3 && Environment.GetEnvironmentVariable("BLUR_POS_DIAG")=="1") Console.WriteLine($"{el.Name} type {pos.Type} raw {v} w {(pos.Type==9?H(stream.Bytes,off+pos.Offset+6):1)} M {el.Matrix}");
                positions[i]=Vector3.Transform(v,el.Matrix);
                if(!float.IsFinite(positions[i].LengthSquared())) throw new InvalidDataException("Posizione non finita.");
                if(tex!=null) tex[i]=new(H(stream.Bytes,off+uv!.Offset),H(stream.Bytes,off+uv.Offset+2));
            }
            var ib=faces[FaceStream(U(p+12))];
            if((long)(faceStart+faceCount)*2>ib.Length) throw new InvalidDataException($"Range indici fuori buffer: mesh@0x{p:X} el {S(p+22)} fs {U(p+16)} strip {U(p+12)} start {faceStart} count {faceCount} ib {ib.Length/2} | faces {string.Join(",",faces.Select(f=>f.Length/2))} | lods {string.Join(" ",Enumerable.Range(0,4).Select(l=>$"[{U(p+84+l*20)},{U(p+88+l*20)},{U(p+92+l*20)},{U(p+96+l*20)},{U(p+100+l*20)}]"))}");
            var indices=new List<int>(); int a=-1,b=-1,parity=0,step=0;
            void Add(int x,int y,int z) { if(x!=y && y!=z && x!=z) indices.AddRange([x,y,z]); }
            for(int i=0;i<faceCount;i++)
            {
                int raw=BinaryPrimitives.ReadUInt16BigEndian(ib.AsSpan((faceStart+i)*2,2));
                if(raw==65535) {a=b=-1;parity=step=0;continue;}
                int c=raw-vertexStart;
                if(c<0 || c>=vertexCount) throw new InvalidDataException($"Indice fuori range mesh: mesh@0x{p:X} el {S(p+22)} i {i} raw {raw} vstart {vertexStart} vcount {vertexCount} fstart {faceStart} fcount {faceCount} strip {U(p+12)} lod {lod}");
                if(U(p+12)==0) { if(step%3==0)a=c; else if(step%3==1)b=c;else Add(a,b,c);step++; }
                else { if(a<0)a=c;else if(b<0)b=c;else { if(parity++%2==0)Add(a,b,c);else Add(b,a,c);a=b;b=c; } }
            }
            string safe=new(el.Name.Select(c=>char.IsLetterOrDigit(c)?c:'_').ToArray());
            // Xenos HEND3N: signed 11/11/10, low bits X, big-endian word.
            // Preserve authored UV seams and hard-edge splits rather than welding vertices.
            var normalAttr=attrs.FirstOrDefault(a=>a.Semantic==3 && a.Type==12);
            var normals=new Vector3[vertexCount];
            for(int i=0;i<vertexCount;i++)
            {
                if(normalAttr==null)continue;
                uint packed=BinaryPrimitives.ReadUInt32BigEndian(stream.Bytes.AsSpan((first+i)*stream.Header.Stride+normalAttr.Offset,4));
                float Signed(uint bits,int width){int mask=(1<<width)-1,sign=1<<(width-1),value=(int)(bits&(uint)mask);return Math.Max(-1,(value>=sign?value-(1<<width):value)/(float)(sign-1));}
                Vector3 n=new(Signed(packed,11),Signed(packed>>11,11),Signed(packed>>22,10));
                Matrix4x4.Invert(el.Matrix,out var inverse);
                n=Vector3.TransformNormal(n,Matrix4x4.Transpose(inverse));
                normals[i]=n.LengthSquared()>1e-10f?Vector3.Normalize(n):Vector3.UnitY;
            }
            if(normalAttr==null)
            {
                for(int i=0;i<indices.Count;i+=3){int a0=indices[i],b0=indices[i+1],c0=indices[i+2];var n=Vector3.Cross(positions[b0]-positions[a0],positions[c0]-positions[a0]);normals[a0]+=n;normals[b0]+=n;normals[c0]+=n;}
                for(int i=0;i<normals.Length;i++)normals[i]=normals[i].LengthSquared()>1e-10f?Vector3.Normalize(normals[i]):Vector3.UnitY;
            }
            if(normalAttr!=null)
            for(int j=0;j<indices.Count;j+=3)
            {
                int a0=indices[j],b0=indices[j+1],c0=indices[j+2];var face=Vector3.Cross(positions[b0]-positions[a0],positions[c0]-positions[a0]);
                if(face.LengthSquared()<1e-12f)continue;face=Vector3.Normalize(face);normalSamples++;
                var n=normals[a0]+normals[b0]+normals[c0];
                if(n.LengthSquared()>1e-8f)normalScore+=Math.Abs(Vector3.Dot(face,Vector3.Normalize(n)));
            }
            // The game is left-handed: front +Z, and the parts it names "left" (door_left, HeadLight_Left, Tyre_FrontLeft)
            // and the left-hand-drive steering wheel sit at -X. OBJ/glTF and the viewer are right-handed, where the car's
            // left is +X: mirror X once here, otherwise every export is a mirror image (plate text reversed).
            for(int i=0;i<positions.Length;i++){positions[i].X=-positions[i].X;normals[i].X=-normals[i].X;}
            // Align triangle winding with stored normals for interoperable OBJ/glTF culling.
            for(int i=0;i<indices.Count;i+=3){int a0=indices[i],b0=indices[i+1],c0=indices[i+2];if(Vector3.Dot(Vector3.Cross(positions[b0]-positions[a0],positions[c0]-positions[a0]),normals[a0]+normals[b0]+normals[c0])<0)(indices[i+1],indices[i+2])=(indices[i+2],indices[i+1]);}
            result.Add((mi,new($"{safe}_{result.Count:D3}",U(p+4),positions,tex,indices.ToArray(),normals,resolve(mi,U(p+4),el.Name))));
        }
        if(Environment.GetEnvironmentVariable("BLUR_NORMAL_REPORT")=="1")Console.WriteLine(FormattableString.Invariant($"HEND3N face alignment: {normalScore/normalSamples:F4} ({normalSamples} faces)"));
        return result;
    }
}

using System;
using System.Collections.Generic;
using Godot;

namespace DwarfRender;

public enum TreeSpecies { Oak = 0, Pine = 1, Birch = 2, Bush = 3, Willow = 4, Spruce = 5, Larch = 6, Palm = 7, Acacia = 8, Kapok = 9, Cypress = 10, Cactus = 11 }

/// <summary>
/// Procedural low-poly trees and bushes (port of the diorama's buildFoliage).
/// Build() returns two meshes whose origin is the base of the trunk: a canopy mesh for
/// DwarfMaterials.Foliage and a bark mesh (trunk + branches) using a shared trunk material.
/// Canopies carry an outer shell, an inner core and leaf cards; the foliage shader shows the
/// right parts for the chosen technique. Place the result with a MeshInstance3D (or MultiMesh
/// for forests: build a few variants per species and reuse them).
/// </summary>
public static class TreeBuilder
{
	static readonly Dictionary<TreeSpecies, (string bark, string leaf)> Colours = new()
	{
		[TreeSpecies.Oak] = ("#6a4428", "#5f8a32"), [TreeSpecies.Pine] = ("#5a3a24", "#3f6c3a"),
		[TreeSpecies.Birch] = ("#d8cfbc", "#8aa640"), [TreeSpecies.Bush] = ("#5a3a24", "#5e8a34"),
		[TreeSpecies.Willow] = ("#5e4630", "#93ad4c"), [TreeSpecies.Spruce] = ("#4a3020", "#2f5737"),
		[TreeSpecies.Larch] = ("#6a4a2c", "#8db24e"), [TreeSpecies.Palm] = ("#8c6c48", "#6f9c3c"),
		[TreeSpecies.Acacia] = ("#5c4630", "#6a8f34"), [TreeSpecies.Kapok] = ("#9a8a70", "#3f7a30"),
		[TreeSpecies.Cypress] = ("#7a5034", "#4d6e3e"), [TreeSpecies.Cactus] = ("#5d8a3c", "#5d8a3c"),
	};

	static ShaderMaterial _barkMat;
	public static ShaderMaterial BarkMaterial => _barkMat ??= DwarfMaterials.CreateObject(Colors.White, GlyphAtlas.Trunk, null, useVertexColor: true);

	sealed class MeshBuf
	{
		public readonly List<Vector3> Pos = new(), Nor = new();
		public readonly List<Color> Col = new();
		public readonly List<Vector2> Uv = new();
		public readonly List<float> C0 = new(), C1 = new();
		public void Tri(Vector3 a, Vector3 b, Vector3 c, Vector3 outward, Color col, Func<Vector3, (Vector3 sph, float layer, float sway, float card, float seed, float part)> attr, Vector2? ua = null, Vector2? ub = null, Vector2? uc = null)
		{
			var n = (b - a).Cross(c - a);
			if (n.Dot(outward) < 0) { (b, c) = (c, b); (ub, uc) = (uc, ub); n = -n; }
			n = n.Normalized();
			// Godot front faces are clockwise: emit a, c, b
			foreach (var (p, uv) in new[] { (a, ua), (c, uc), (b, ub) })
			{
				Pos.Add(p); Nor.Add(n); Col.Add(col); Uv.Add(uv ?? Vector2.Zero);
				if (attr != null)
				{
					var t = attr(p);
					C0.Add(t.sph.X); C0.Add(t.sph.Y); C0.Add(t.sph.Z); C0.Add(t.layer);
					C1.Add(t.sway); C1.Add(t.card); C1.Add(t.seed); C1.Add(t.part);
				}
			}
		}
		public ArrayMesh ToMesh(bool foliage, ArrayMesh into = null, Material material = null)
		{
			if (Pos.Count == 0) return into;
			var arrays = new Godot.Collections.Array(); arrays.Resize((int)Mesh.ArrayType.Max);
			arrays[(int)Mesh.ArrayType.Vertex] = Pos.ToArray();
			arrays[(int)Mesh.ArrayType.Normal] = Nor.ToArray();
			arrays[(int)Mesh.ArrayType.Color] = Col.ToArray();
			arrays[(int)Mesh.ArrayType.TexUV] = Uv.ToArray();
			Mesh.ArrayFormat flags = 0;
			if (foliage)
			{
				arrays[(int)Mesh.ArrayType.Custom0] = C0.ToArray();
				arrays[(int)Mesh.ArrayType.Custom1] = C1.ToArray();
				long f = (long)Mesh.ArrayCustomFormat.RgbaFloat;
				flags = (Mesh.ArrayFormat)((f << (int)Mesh.ArrayFormat.FormatCustom0Shift) | (f << (int)Mesh.ArrayFormat.FormatCustom1Shift));
			}
			var m = into ?? new ArrayMesh();
			m.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, null, null, flags);
			m.SurfaceSetMaterial(m.GetSurfaceCount() - 1, material ?? (foliage ? DwarfMaterials.Foliage : BarkMaterial));
			return m;
		}

		/// <summary>This buffer as the detailed level and <paramref name="coarse"/> as its LOD (one vertex buffer, two index
		/// lists); Godot draws the coarse one once <paramref name="lodEdge"/> world units are under a pixel.</summary>
		public ArrayMesh ToMeshWithLod(MeshBuf coarse, float lodEdge, bool foliage, ArrayMesh into, Material material)
		{
			if (Pos.Count == 0) return into;
			int n0 = Pos.Count, n1 = coarse.Pos.Count;
			Pos.AddRange(coarse.Pos); Nor.AddRange(coarse.Nor); Col.AddRange(coarse.Col); Uv.AddRange(coarse.Uv);
			C0.AddRange(coarse.C0); C1.AddRange(coarse.C1);
			var full = new int[n0];
			for (int i = 0; i < n0; i++) full[i] = i;
			var low = new int[n1];
			for (int i = 0; i < n1; i++) low[i] = n0 + i;
			var arrays = new Godot.Collections.Array(); arrays.Resize((int)Mesh.ArrayType.Max);
			arrays[(int)Mesh.ArrayType.Vertex] = Pos.ToArray();
			arrays[(int)Mesh.ArrayType.Normal] = Nor.ToArray();
			arrays[(int)Mesh.ArrayType.Color] = Col.ToArray();
			arrays[(int)Mesh.ArrayType.TexUV] = Uv.ToArray();
			arrays[(int)Mesh.ArrayType.Index] = full;
			Mesh.ArrayFormat flags = 0;
			if (foliage)
			{
				arrays[(int)Mesh.ArrayType.Custom0] = C0.ToArray();
				arrays[(int)Mesh.ArrayType.Custom1] = C1.ToArray();
				long f = (long)Mesh.ArrayCustomFormat.RgbaFloat;
				flags = (Mesh.ArrayFormat)((f << (int)Mesh.ArrayFormat.FormatCustom0Shift) | (f << (int)Mesh.ArrayFormat.FormatCustom1Shift));
			}
			var lods = new Godot.Collections.Dictionary();
			if (n1 > 0) lods[lodEdge] = low;
			into.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, null, lods, flags);
			into.SurfaceSetMaterial(into.GetSurfaceCount() - 1, material ?? (foliage ? DwarfMaterials.Foliage : BarkMaterial));
			return into;
		}
	}

	static float JHash(float x, float y, float z) { double v = Math.Sin(x * 127.1 + y * 311.7 + z * 74.7) * 43758.5453; return (float)(v - Math.Floor(v)); }

	// Icosahedron subdivided once (80 faces), unit radius.
	static List<(Vector3, Vector3, Vector3)> Icosphere()
	{
		float t = (1f + MathF.Sqrt(5f)) / 2f;
		var v = new[] { new Vector3(-1, t, 0), new Vector3(1, t, 0), new Vector3(-1, -t, 0), new Vector3(1, -t, 0), new Vector3(0, -1, t), new Vector3(0, 1, t),
		                new Vector3(0, -1, -t), new Vector3(0, 1, -t), new Vector3(t, 0, -1), new Vector3(t, 0, 1), new Vector3(-t, 0, -1), new Vector3(-t, 0, 1) };
		int[] f = { 0,11,5, 0,5,1, 0,1,7, 0,7,10, 0,10,11, 1,5,9, 5,11,4, 11,10,2, 10,7,6, 7,1,8, 3,9,4, 3,4,2, 3,2,6, 3,6,8, 3,8,9, 4,9,5, 2,4,11, 6,2,10, 8,6,7, 9,8,1 };
		var tris = new List<(Vector3, Vector3, Vector3)>();
		for (int i = 0; i < f.Length; i += 3)
		{
			Vector3 a = v[f[i]].Normalized(), b = v[f[i + 1]].Normalized(), c = v[f[i + 2]].Normalized();
			Vector3 ab = ((a + b) / 2).Normalized(), bc = ((b + c) / 2).Normalized(), ca = ((c + a) / 2).Normalized();
			tris.Add((a, ab, ca)); tris.Add((b, bc, ab)); tris.Add((c, ca, bc)); tris.Add((ab, bc, ca));
		}
		return tris;
	}
	static readonly List<(Vector3, Vector3, Vector3)> Ico = Icosphere();
	static readonly List<(Vector3, Vector3, Vector3)> Ico0 = Icosahedron();
	static readonly List<(Vector3, Vector3, Vector3)> Octa = Octahedron();

	// Eight faces: the coarsest blobs, for trees a few pixels across.
	static List<(Vector3, Vector3, Vector3)> Octahedron()
	{
		var tris = new List<(Vector3, Vector3, Vector3)>();
		Vector3[] ring = { Vector3.Right, Vector3.Back, Vector3.Left, Vector3.Forward };
		for (int i = 0; i < 4; i++)
		{
			tris.Add((Vector3.Up, ring[i], ring[(i + 1) % 4]));
			tris.Add((Vector3.Down, ring[(i + 1) % 4], ring[i]));
		}
		return tris;
	}

	/// <summary>Tree levels of detail: 0 full, 1 coarse (20-face blobs), 2 coarsest (8-face blobs, 3-sided cones and trunk).</summary>
	public const int Coarsest = 2;

	// The plain icosahedron (20 faces): the coarse LOD's blobs (shading follows the canopy's spherical normals, not the facets).
	static List<(Vector3, Vector3, Vector3)> Icosahedron()
	{
		var tris = new List<(Vector3, Vector3, Vector3)>();
		var fine = Ico;
		for (int i = 0; i < fine.Count; i += 4)
		{
			// Each fine group of four came from one face (a, b, c): its first three triangles start at a, b, c.
			tris.Add((fine[i].Item1, fine[i + 1].Item1, fine[i + 2].Item1));
		}
		return tris;
	}

	static void Blob(MeshBuf mb, Vector3 c, float r, float squash, int seed, Color col,
	                 Func<Vector3, (Vector3, float, float, float, float, float)> attr, int level = 0)
	{
		Vector3 J(Vector3 p)
		{
			float k = 1 + (JHash(MathF.Round(p.X * 100) + seed, MathF.Round(p.Y * 100), MathF.Round(p.Z * 100)) - 0.5f) * 0.32f;
			return new Vector3(p.X * k * r, p.Y * k * r * squash, p.Z * k * r) + c;
		}
		// The octahedron is scaled to hold about the 20-face blob's volume (its mean radius is ~0.70 of its corners', the
		// icosahedron's ~0.87): unscaled, the coarsest forest looked thinner and darker.
		float grow = level >= 2 ? 1.25f : 1f;
		foreach (var (a, b, d) in level switch { 0 => Ico, 1 => Ico0, _ => Octa }) { var A = J(a * grow); var B = J(b * grow); var D = J(d * grow); mb.Tri(A, B, D, (A + B + D) / 3 - c, col, attr); }
	}

	static void Cone(MeshBuf mb, Vector3 c, float r, float h, int seed, Color col, Func<Vector3, (Vector3, float, float, float, float, float)> attr, int N = 7)
	{
		Vector3 Ring(int i, float y, float rr)
		{
			float a = i % N * MathF.Tau / N;
			var p = new Vector3(MathF.Cos(a) * rr, y, MathF.Sin(a) * rr);
			float k = 1 + (JHash(MathF.Round(p.X * 100) + seed, MathF.Round(y * 100), MathF.Round(p.Z * 100)) - 0.5f) * 0.22f;
			return new Vector3(p.X * k, y, p.Z * k) + c;
		}
		float y0 = -h / 2, y1 = 0, y2 = h / 2;
		var top = new Vector3(0, y2, 0) + c;
		for (int i = 0; i < N; i++)
		{
			Vector3 a0 = Ring(i, y0, r), b0 = Ring(i + 1, y0, r), a1 = Ring(i, y1, r * 0.5f), b1 = Ring(i + 1, y1, r * 0.5f);
			var mid = (a0 + b0) / 2 - new Vector3(c.X, a0.Y, c.Z);
			mb.Tri(a0, b0, b1, mid, col, attr); mb.Tri(a0, b1, a1, mid, col, attr);
			mb.Tri(a1, b1, top, mid, col, attr);
			mb.Tri(a0, new Vector3(c.X, y0 + c.Y, c.Z), b0, Vector3.Down, col, attr);
		}
	}

	static void Cylinder(MeshBuf mb, Vector3 a, Vector3 b, float r0, float r1, Color col, int N = 6)
	{
		var axis = (b - a).Normalized();
		var side = Mathf.Abs(axis.Y) < 0.9f ? axis.Cross(Vector3.Up).Normalized() : axis.Cross(Vector3.Right).Normalized();
		var side2 = axis.Cross(side);
		for (int i = 0; i < N; i++)
		{
			float t0 = i * MathF.Tau / N, t1 = (i + 1) * MathF.Tau / N;
			Vector3 d0 = side * MathF.Cos(t0) + side2 * MathF.Sin(t0), d1 = side * MathF.Cos(t1) + side2 * MathF.Sin(t1);
			Vector3 p0 = a + d0 * r0, p1 = a + d1 * r0, q0 = b + d0 * r1, q1 = b + d1 * r1;
			var outward = (d0 + d1) / 2;
			mb.Tri(p0, p1, q1, outward, col, null); mb.Tri(p0, q1, q0, outward, col, null);
			mb.Tri(q0, q1, b, axis, col, null);
		}
	}

	/// <summary>Build one tree or bush. seed varies the shape; cardSize matches DwarfRenderSettings.CardSize.</summary>
	/// <summary>Builds a tree. With <paramref name="into"/>, both parts go into that one mesh (canopy surface, then bark) with
	/// the given materials (for MultiMesh instancing) and it is returned as both.</summary>
	/// <para>With <paramref name="lodEdge"/> &gt; 0 (needs <paramref name="into"/>) the mesh also carries a coarse LOD (20-face
	/// blobs, 4-sided cones and trunk, no branches or leaf cards: about a quarter of the triangles) that Godot draws, in the
	/// view and in shadows, once that many world units fit in a pixel.</para></summary>
	/// <para>With <paramref name="coreMaterial"/> (needs <paramref name="into"/>) the inner core is a surface of its own with
	/// that material (<see cref="DwarfMaterials.FoliageCore"/>: opaque, so it takes early depth tests).</para>
	public static (ArrayMesh canopy, ArrayMesh bark) Build(TreeSpecies species, float scale = 1f, int seed = 1, float cardSize = 0.5f,
		ArrayMesh into = null, Material canopyMaterial = null, Material barkMaterial = null, bool leafCards = true, float lodEdge = 0f,
		Material coreMaterial = null, int level = 0)
	{
		bool split = into != null && coreMaterial != null;
		var (canopy, core, bark) = Shape(species, scale, seed, cardSize, leafCards && level == 0, level, split);
		if (into != null && lodEdge > 0f && level == 0)
		{
			var (canopyLow, coreLow, barkLow) = Shape(species, scale, seed, cardSize, leafCards: false, 1, split);
			if (split) core.ToMeshWithLod(coreLow, lodEdge, true, into, coreMaterial); // first: drawn before the shell's layers
			canopy.ToMeshWithLod(canopyLow, lodEdge, true, into, canopyMaterial);
			bark.ToMeshWithLod(barkLow, lodEdge, false, into, barkMaterial);
			return (into, into);
		}
		if (into != null)
		{
			if (split) core.ToMesh(true, into, coreMaterial);
			canopy.ToMesh(true, into, canopyMaterial); bark.ToMesh(false, into, barkMaterial); return (into, into);
		}
		return (canopy.ToMesh(true), bark.ToMesh(false));
	}

	// One level of detail; the same seed gives the same tree (blob places, colours) at either. The core goes into the canopy
	// buffer unless split.
	static (MeshBuf canopy, MeshBuf core, MeshBuf bark) Shape(TreeSpecies species, float scale, int seed, float cardSize, bool leafCards,
		int level, bool split)
	{
		bool coarse = level > 0;
		int cyl = level switch { 0 => 6, 1 => 4, _ => 3 }, cone = level switch { 0 => 7, 1 => 4, _ => 3 };
		var rnd = new Random(seed * 7919 + (int)species * 104729);
		float R() => (float)rnd.NextDouble();
		var (barkHex, leafHex) = Colours[species];
		float tint = 0.9f + R() * 0.2f;
		var leafC = Color.FromHtml(leafHex); leafC = new Color(leafC.R * tint * (0.95f + R() * 0.1f), leafC.G * tint, leafC.B * tint);
		var barkC = Color.FromHtml(barkHex);
		float s = scale, seedF = (int)species + (seed * 0.137f) % 1f;
		var canopy = new MeshBuf(); var bark = new MeshBuf();
		var core = split ? new MeshBuf() : canopy;
		var baseP = new Vector3(0, -0.15f, 0);
		var blobs = new List<(Vector3 c, float r, float sq, Vector3 sphC, float h)>();
		float H = 1; bool cones = false;

		switch (species)
		{
			case TreeSpecies.Oak:
			{
				float h = 3.0f * s; var top = baseP + new Vector3(0, h, 0);
				Cylinder(bark, baseP, top, 0.32f * s, 0.2f * s, barkC, cyl);
				var C = top + new Vector3(0, 0.8f * s, 0);
				blobs.Add((top + new Vector3(0, 1.0f * s, 0), 1.8f * s, 0.85f, C, 0));
				int n = 3 + (int)(R() * 2);
				for (int i = 0; i < n; i++)
				{
					float a = seed * 6.283f + i * 6.283f / n + R() * 0.6f;
					var c = top + new Vector3(MathF.Cos(a) * 1.35f * s, (R() * 0.7f - 0.15f) * s, MathF.Sin(a) * 1.35f * s);
					blobs.Add((c, (1.05f + R() * 0.4f) * s, 0.85f, C, 0));
					if (!coarse) Cylinder(bark, top + new Vector3(0, -0.7f * s, 0), c, 0.13f * s, 0.07f * s, barkC); // branches: hidden in the canopy far out
				}
				H = h + 2.8f * s; break;
			}
			case TreeSpecies.Birch:
			{
				float h = 3.8f * s; var top = baseP + new Vector3(0, h, 0);
				Cylinder(bark, baseP, top, 0.17f * s, 0.11f * s, barkC, cyl);
				var C = top + new Vector3(0, 0.5f * s, 0);
				blobs.Add((top + new Vector3(0, 0.9f * s, 0), 1.15f * s, 1.35f, C, 0));
				blobs.Add((top + new Vector3(0.5f * s, -0.4f * s, 0.2f * s), 0.9f * s, 1.25f, C, 0));
				blobs.Add((top + new Vector3(-0.4f * s, -0.1f * s, -0.4f * s), 0.85f * s, 1.25f, C, 0));
				H = h + 2.4f * s; break;
			}
			case TreeSpecies.Pine:
			{
				float h = 4.6f * s; var top = baseP + new Vector3(0, h, 0);
				Cylinder(bark, baseP, top, 0.24f * s, 0.1f * s, barkC, cyl);
				cones = true; float y = 1.4f * s;
				foreach (var (r, hh) in new[] { (1.75f, 2.1f), (1.35f, 1.9f), (0.95f, 1.7f), (0.55f, 1.3f) })
				{
					var c = baseP + new Vector3(0, y + hh * s / 2, 0);
					blobs.Add((c, r * s, 0, baseP + new Vector3(0, y - 0.4f * s, 0), hh * s));
					y += hh * s * 0.62f;
				}
				H = y + 1.0f * s; break;
			}
			case TreeSpecies.Willow:
			{
				// A short, thick trunk under a low dome, with curtains of leaves hanging all round it.
				float h = 2.2f * s; var top = baseP + new Vector3(0, h, 0);
				Cylinder(bark, baseP, top, 0.4f * s, 0.28f * s, barkC, cyl);
				var C = top + new Vector3(0, 0.4f * s, 0);
				blobs.Add((top + new Vector3(0, 0.9f * s, 0), 1.9f * s, 0.6f, C, 0));
				int n = 6;
				for (int i = 0; i < n; i++)
				{
					float a = seed * 1.7f + i * MathF.Tau / n + R() * 0.4f;
					var c = top + new Vector3(MathF.Cos(a) * 1.65f * s, (-0.45f - R() * 0.25f) * s, MathF.Sin(a) * 1.65f * s);
					blobs.Add((c, (0.7f + R() * 0.15f) * s, 1.9f, C, 0));
					if (!coarse) Cylinder(bark, top, c + new Vector3(0, 0.9f * s, 0), 0.12f * s, 0.06f * s, barkC);
				}
				H = h + 1.8f * s; break;
			}
			case TreeSpecies.Spruce:
			case TreeSpecies.Larch:
			{
				// Spruce: a tall, dense, dark spire of many tiers. Larch: fewer, narrower tiers with gaps, light green.
				bool larch = species == TreeSpecies.Larch;
				float h = (larch ? 5.0f : 5.2f) * s; var top = baseP + new Vector3(0, h, 0);
				Cylinder(bark, baseP, top, 0.2f * s, 0.08f * s, barkC, cyl);
				cones = true; float y = (larch ? 1.8f : 1.0f) * s;
				var tiers = larch
					? new[] { (1.2f, 1.5f), (1.0f, 1.4f), (0.8f, 1.3f), (0.6f, 1.1f), (0.38f, 0.9f) }
					: new[] { (1.25f, 1.7f), (1.05f, 1.6f), (0.9f, 1.5f), (0.72f, 1.3f), (0.52f, 1.1f), (0.32f, 0.9f) };
				foreach (var (r, hh) in tiers)
				{
					var c = baseP + new Vector3(0, y + hh * s / 2, 0);
					blobs.Add((c, r * s, 0, baseP + new Vector3(0, y - 0.4f * s, 0), hh * s));
					y += hh * s * (larch ? 0.72f : 0.55f);
				}
				H = y + 1.0f * s; break;
			}
			case TreeSpecies.Palm:
			{
				// A slender trunk curving off to one side, a crown of drooping fronds.
				float h = 5.0f * s, lean = (0.7f + R() * 0.6f) * s, dir = seed * 2.399f + R();
				var leanV = new Vector3(MathF.Cos(dir), 0, MathF.Sin(dir));
				Vector3 Trunk(float f) => baseP + new Vector3(0, f * h, 0) + leanV * lean * f * f;
				int segs = coarse ? 2 : 5;
				for (int k = 0; k < segs; k++)
					Cylinder(bark, Trunk(k / (float)segs), Trunk((k + 1) / (float)segs), (0.22f - 0.08f * k / segs) * s, (0.22f - 0.08f * (k + 1) / segs) * s, barkC, cyl);
				var T = Trunk(1);
				blobs.Add((T + new Vector3(0, 0.15f * s, 0), 0.5f * s, 0.8f, T, 0));
				int n = 7;
				for (int i = 0; i < n; i++)
				{
					float a = seed * 0.9f + i * MathF.Tau / n + R() * 0.3f;
					var d = new Vector3(MathF.Cos(a), 0, MathF.Sin(a));
					blobs.Add((T + d * 0.85f * s + new Vector3(0, -0.15f * s, 0), 0.62f * s, 0.32f, T, 0));
					blobs.Add((T + d * 1.6f * s + new Vector3(0, (-0.55f - R() * 0.2f) * s, 0), 0.5f * s, 0.3f, T, 0));
				}
				H = h + 0.6f * s; break;
			}
			case TreeSpecies.Acacia:
			{
				// A short trunk forking into a few limbs under a wide, flat umbrella crown.
				float h = 2.4f * s; var top = baseP + new Vector3(0, h, 0);
				Cylinder(bark, baseP, top, 0.22f * s, 0.16f * s, barkC, cyl);
				var C = top + new Vector3(0, 1.4f * s, 0);
				blobs.Add((top + new Vector3(0, 1.7f * s, 0), 2.3f * s, 0.26f, C, 0));
				int n = 3;
				for (int i = 0; i < n; i++)
				{
					float a = seed * 2.1f + i * MathF.Tau / n + R() * 0.5f;
					var e = top + new Vector3(MathF.Cos(a) * 1.3f * s, 1.2f * s, MathF.Sin(a) * 1.3f * s);
					Cylinder(bark, top, e, 0.13f * s, 0.08f * s, barkC, cyl); // limbs show under the flat crown
					blobs.Add((e + new Vector3(0, 0.45f * s, 0), (1.1f + R() * 0.3f) * s, 0.3f, C, 0));
				}
				H = h + 2.3f * s; break;
			}
			case TreeSpecies.Kapok:
			{
				// A jungle giant: a tall pale trunk on flaring buttress roots, a broad crown high above the rest.
				float h = 6.5f * s; var top = baseP + new Vector3(0, h, 0);
				Cylinder(bark, baseP, top, 0.45f * s, 0.3f * s, barkC, cyl);
				int roots = 4;
				for (int i = 0; i < roots; i++)
				{
					float a = seed * 1.3f + i * MathF.Tau / roots;
					Cylinder(bark, baseP + new Vector3(MathF.Cos(a) * 1.1f * s, 0, MathF.Sin(a) * 1.1f * s), baseP + new Vector3(0, 1.9f * s, 0),
						0.16f * s, 0.24f * s, barkC, cyl);
				}
				var C = top + new Vector3(0, 0.6f * s, 0);
				blobs.Add((top + new Vector3(0, 0.9f * s, 0), 2.2f * s, 0.5f, C, 0));
				int n = 4 + (int)(R() * 2);
				for (int i = 0; i < n; i++)
				{
					float a = seed * 6.283f + i * MathF.Tau / n + R() * 0.5f;
					var c = top + new Vector3(MathF.Cos(a) * 2.0f * s, (0.2f + R() * 0.5f) * s, MathF.Sin(a) * 2.0f * s);
					blobs.Add((c, (1.4f + R() * 0.4f) * s, 0.5f, C, 0));
					if (!coarse) Cylinder(bark, top + new Vector3(0, -0.8f * s, 0), c, 0.18f * s, 0.09f * s, barkC);
				}
				H = h + 2.4f * s; break;
			}
			case TreeSpecies.Cypress:
			{
				// A bald cypress: a swollen, flared base and a tall, narrow column of foliage.
				var flare = baseP + new Vector3(0, 0.8f * s, 0);
				Cylinder(bark, baseP, flare, 0.58f * s, 0.28f * s, barkC, cyl);
				var top = baseP + new Vector3(0, 5.6f * s, 0);
				Cylinder(bark, flare, top, 0.28f * s, 0.12f * s, barkC, cyl);
				var C = baseP + new Vector3(0, 4.0f * s, 0);
				blobs.Add((baseP + new Vector3(0, 2.7f * s, 0), 0.95f * s, 1.7f, C, 0));
				blobs.Add((baseP + new Vector3(0.15f * s, 4.4f * s, 0.1f * s), 0.8f * s, 1.8f, C, 0));
				blobs.Add((baseP + new Vector3(0, 5.9f * s, 0), 0.55f * s, 1.8f, C, 0));
				H = 7.0f * s; break;
			}
			case TreeSpecies.Cactus:
			{
				// A saguaro: no leaves, a ribbed green column with an arm or two turning up.
				int ribs = cyl + 2;
				var top = baseP + new Vector3(0, 3.2f * s, 0);
				Cylinder(bark, baseP, top, 0.32f * s, 0.28f * s, barkC, ribs);
				Cylinder(bark, top, top + new Vector3(0, 0.25f * s, 0), 0.28f * s, 0.12f * s, barkC, ribs);
				int arms = 1 + (int)(R() * 2);
				for (int i = 0; i < arms; i++)
				{
					float a = seed * 2.4f + i * MathF.PI + R() * 0.6f;
					var d = new Vector3(MathF.Cos(a), 0, MathF.Sin(a));
					var from = baseP + new Vector3(0, (1.2f + R() * 0.6f) * s, 0);
					var elbow = from + d * 0.75f * s + new Vector3(0, 0.15f * s, 0);
					var tip = elbow + new Vector3(0, (1.0f + R() * 0.5f) * s, 0);
					Cylinder(bark, from, elbow, 0.2f * s, 0.2f * s, barkC, ribs);
					Cylinder(bark, elbow, tip, 0.2f * s, 0.17f * s, barkC, ribs);
				}
				H = 3.5f * s; break;
			}
			default: // bush
			{
				baseP = Vector3.Zero;
				blobs.Add((baseP + new Vector3(0, 0.45f * s, 0), 0.75f * s, 0.75f, baseP, 0));
				if (R() < 0.7f) blobs.Add((baseP + new Vector3((R() - 0.5f) * 0.9f * s, 0.35f * s, (R() - 0.5f) * 0.9f * s), 0.55f * s, 0.8f, baseP, 0));
				H = 1.8f * s; break;
			}
		}

		foreach (var bl in blobs)
		{
			float sqSph = cones ? 0.6f : 1f;
			Func<Vector3, (Vector3, float, float, float, float, float)> Attr(float layer, float card, float part) => p =>
			{
				var d = p - bl.sphC; var sph = new Vector3(d.X, d.Y * sqSph, d.Z).Normalized();
				return (sph, layer, Mathf.Clamp((p.Y - baseP.Y) / H, 0, 1), card, seedF, part);
			};
			if (cones)
			{
				Cone(canopy, bl.c, bl.r, bl.h, seed * 97, leafC, Attr(0, 0, 0), cone);
				Cone(core, bl.c, bl.r * 0.62f, bl.h * 0.8f, seed * 53, leafC, Attr(1, 0, 1), cone);
			}
			else
			{
				Blob(canopy, bl.c, bl.r, bl.sq, seed * 97, leafC, Attr(0, 0, 0), level);
				Blob(core, bl.c, bl.r * 0.66f, bl.sq, seed * 53, leafC, Attr(1, 0, 1), level);
			}
			// Leaf cards scattered over the blob surface, facing roughly outward.
			var cc = cones ? bl.c + new Vector3(0, -bl.h * 0.15f, 0) : bl.c;
			float cr = cones ? bl.r * 0.8f : bl.r, csq = cones ? bl.h / bl.r * 0.4f : bl.sq;
			float size = cardSize * (cones ? 0.85f : Mathf.Min(1, 0.6f + s * 0.4f));
			int count = leafCards ? (int)MathF.Round(18 * cr * cr) : 0; // cards only matter to the leaf-card technique
			var cardAttr = Attr(0, 1, 2);
			for (int k = 0; k < count; k++)
			{
				var dir = new Vector3(R() * 2 - 1, R() * 2 - 1, R() * 2 - 1).Normalized();
				var pos = cc + new Vector3(dir.X, dir.Y * csq, dir.Z) * cr * (0.78f + 0.3f * R());
				var nrm = (dir + new Vector3(R() - 0.5f, R() - 0.5f, R() - 0.5f) * 1.2f).Normalized();
				var t1 = (Mathf.Abs(nrm.Y) < 0.9f ? nrm.Cross(Vector3.Up) : nrm.Cross(Vector3.Right)).Normalized();
				var t2 = nrm.Cross(t1);
				float rot = R() * MathF.Tau; var ax = t1 * MathF.Cos(rot) + t2 * MathF.Sin(rot); var ay = nrm.Cross(ax);
				Vector3 hx = ax * size * 0.35f, hy = ay * size * 0.5f;
				Vector3 p00 = pos - hx - hy, p10 = pos + hx - hy, p11 = pos + hx + hy, p01 = pos - hx + hy;
				canopy.Tri(p00, p10, p11, nrm, leafC, cardAttr, new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1));
				canopy.Tri(p00, p11, p01, nrm, leafC, cardAttr, new Vector2(0, 0), new Vector2(1, 1), new Vector2(0, 1));
			}
		}
		return (canopy, core, bark);
	}
}

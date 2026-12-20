using System;
using System.Collections.Generic;
using Godot;

namespace DwarfRender;

/// <summary>
/// The pixel-art / ASCII renderer. Add ONE of these to your main scene and point GameCamera
/// at your existing Camera3D. Your camera keeps doing everything it does now (movement, zoom,
/// mouse picking); this node copies it every frame into two low-resolution SubViewports that
/// share your 3D world, applies the post pass there, and draws the result full-screen
/// underneath your UI.
///
///   Art viewport  : your scene at art resolution + post_color.gdshader (outlines, palette...)
///   Ids viewport  : same view, writes object id + depth per art pixel (only while ASCII shows)
///   Present       : full-screen TextureRect with present.gdshader (upscale, magnify, ASCII, CRT)
///
/// Pipeline order and maths are a 1:1 port of the "Voxel Pixel Shader Diorama" prototype.
/// </summary>
public partial class DwarfRenderer : Node
{
	public static DwarfRenderer Instance { get; private set; }

	[Export] public NodePath GameCamera { get; set; }
	[Export] public DwarfRenderSettings Settings { get; set; }
	[Export] public NodePath SunLight { get; set; }                 // optional: DirectionalLight3D (shadows skipped in the all-text far view)
	[Export] public bool DisableMain3D { get; set; } = true;        // the main window no longer renders 3D itself (saves a full render)
	[Export(PropertyHint.Range, "1,20,1")] public int ArtLayer { get; set; } = 20;   // render layers reserved for the post quads:
	[Export(PropertyHint.Range, "1,20,1")] public int IdsLayer { get; set; } = 19;   //   don't put your own objects on these two
	[Export(PropertyHint.Range, "1,20,1")] public int SunLayer { get; set; } = 18;   // the sun alone, hidden from the ids pass
	[Export] public bool IdsSkipSun { get; set; } = true;
	/// <summary>Dev: never render the ids pass (glyphs read garbage; measures what the pass costs).</summary>
	public bool DevNoIds { get; set; }
	/// <summary>Ids come from the art pass's own buffers (<see cref="IdsEffect"/>), not a second render of the scene.
	/// False (or no RenderingDevice) uses the old ids viewport.</summary>
	[Export] public bool IdsFromArtPass { get; set; } = true;
	/// <summary>Dev: render both and let <see cref="CompareIds"/> diff them.</summary>
	public bool DevBothIds { get; set; }
	IdsEffect? _idsFx;
	[Export] public int CanvasLayerIndex { get; set; } = -100;      // present layer; your UI must be on a higher CanvasLayer
	[Export] public bool CreateTuningPanel { get; set; } = true;    // F10 toggles the runtime slider panel
	[Export] public bool SyncEnvironment { get; set; } = true;      // copy ambient/background/fog from your WorldEnvironment every frame

	/// <summary>Raised when a setting that needs re-meshing changed (EdgeRounding, CardSize). Re-mesh chunks / rebuild trees.</summary>
	public event Action MeshSettingsChanged;

	/// <summary>Optional: your camera controller can set these instead of the automatic zoom / focus detection.</summary>
	public float? ZoomOverride { get; set; }
	public Vector3? FocusOverride { get; set; }
	/// <summary>Game clock, 0..1 from midnight: with DayNightCycle on, the sun follows it (6:00 sunrise, 18:00 sunset).</summary>
	public float? TimeOfDay { get; set; }

	/// <summary>The sun as it stands: 0 night .. 1 full day, and how low it is (0 .. 1, morning and evening). For looks that light themselves (the fog of war's map).</summary>
	public float Daylight { get; private set; } = 1f;
	public float Dusk { get; private set; }
	/// <summary>Drive the sun, ambient light and sky from the settings (sun angle, warmth, ambient), like the diorama.</summary>
	[Export] public bool ControlLighting { get; set; } = true;
	Vector3 _sunAxis; Color _skyDay; bool _sunAxisSet;

	/// <summary>Current ASCII amount (0..1) and whether the far view is all text; useful for gameplay/UI.</summary>
	public float AsciiAmount { get; private set; }
	public bool FarViewIsText { get; private set; }
	/// <summary>Current zoom (1 = the reference view, above 1 zoomed in) and the art resolution, for readouts.</summary>
	public float Zoom { get; private set; } = 1f;
	public Vector2I ArtSize => new(_lw, _lh);
	/// <summary>World units per art pixel at the focus (what one art pixel covers on the ground).</summary>
	public float TexelWorld { get; private set; } = 1f;
	/// <summary>Screen pixels per art pixel this frame (after zoom growth and between-step scaling).</summary>
	public float PixelScreen { get; private set; } = 1f;
	bool _shadowsFar;
	/// <summary>Sub-texel camera remainder (texture axes) the present pass applies this frame: with <see cref="ArtSize"/> and
	/// <see cref="PixelScreen"/> it maps a screen pixel to its art texel (t = art/2 + (px - screen/2) / PixelScreen + sub).</summary>
	public Vector2 SubTexel { get; private set; }
	/// <summary>Keep the ids image (linear depth per art texel) up to date even with no ASCII showing: for 2D layers that
	/// depth-test against the scene (the item sprites).</summary>
	public bool KeepIds { get; set; }
	/// <summary>The ids image (R glyph group, G linear view depth in world units; 0 = sky), art-sized.</summary>
	public Texture2D IdsTexture => _idsFx != null ? _idsFx.Texture : _ids.GetTexture();

	// Zoom steps: the current step (log of world units per texel, base ZoomStep); the pixel-grid anchor and its whole-texel base.
	int _scaleStep = int.MinValue, _allocStep = int.MinValue + 1; float _stepBase;
	Vector3 _gridAnchor; Vector2 _gridBase, _lastGrid; Basis _lastBasis; float _lastWpt; bool _gridSet;

	Camera3D _game, _artCam, _idsCam;
	SubViewport _art, _ids;
	/// <summary>The ids pass target (R = glyph group / 255, G = linear depth), for diagnostics.</summary>
	public SubViewport IdsViewport => _ids;
	public SubViewport ArtViewport => _art;
	MeshInstance3D _artQuad, _idsQuad;
	ShaderMaterial _post, _postIds, _present;
	/// <summary>The post pass's material (outlines, grade, palette): for the game to feed it more (the clear water's column texture).</summary>
	public ShaderMaterial Post => _post;
	TextureRect _rect;
	DirectionalLight3D _sun; bool _sunShadowDefault;
	Godot.Environment _envOverride;
	ImageTexture3D _lut; (PaletteName, int) _lutKey = ((PaletteName)(-1), -1);
	float _lastRounding = -1, _lastCards = -1;
	int _lw, _lh;
	readonly Vector4[] _markers = new Vector4[64];
	readonly Vector3[] _markerCols = new Vector3[64];

	static uint Bit(int layer) => 1u << (layer - 1);

	public override void _EnterTree() => Instance = this;
	public override void _ExitTree()
	{
		if (Instance == this) Instance = null;
		if (_artCam != null) _artCam.Compositor = null;
		_idsFx?.Release();
		_idsFx = null;
	}

	public override void _Ready()
	{
		Settings ??= new DwarfRenderSettings();
		_game = GetNodeOrNull<Camera3D>(GameCamera);
		if (_game == null) { GD.PushError("DwarfRenderer: set GameCamera to your Camera3D."); SetProcess(false); return; }
		_sun = SunLight != null && !SunLight.IsEmpty ? GetNodeOrNull<DirectionalLight3D>(SunLight) : null;
		if (_sun != null) _sunShadowDefault = _sun.ShadowEnabled;

		var world = GetViewport().FindWorld3D();
		if (DisableMain3D) GetViewport().Disable3D = true;

		_art = MakeViewport("DR_Art", world, hdr: false);
		_ids = MakeViewport("DR_Ids", world, hdr: true);
		_ids.PositionalShadowAtlasSize = 0;
		_artCam = new Camera3D { Name = "DR_ArtCamera", CullMask = 0xFFFFF & ~Bit(IdsLayer) };
		_idsCam = new Camera3D { Name = "DR_IdsCamera", CullMask = 0xFFFFF & ~Bit(ArtLayer) };
		_art.AddChild(_artCam); _ids.AddChild(_idsCam);
		// The ids pass needs no light: the sun goes on its own layer the ids camera doesn't see, so that pass doesn't redraw
		// the shadow cascades (each viewport renders its own) for an unshaded read of depth and roughness.
		if (_sun != null && IdsSkipSun) { _sun.Layers = Bit(SunLayer); _idsCam.CullMask &= ~Bit(SunLayer); }
		_artCam.Current = true; _idsCam.Current = true;

		_envOverride = BuildEnvironment(world.Environment);
		_artCam.Environment = _envOverride; _idsCam.Environment = _envOverride;

		_post = new ShaderMaterial { Shader = GD.Load<Shader>(DwarfMaterials.ShaderDir + "post_color.gdshader") };
		_postIds = new ShaderMaterial { Shader = GD.Load<Shader>(DwarfMaterials.ShaderDir + "post_ids.gdshader") };
		// The post quads read the screen copy, so they draw in the transparent pass: first among transparents, so overlays
		// (cursors, markers, labels, translucent ghosts) still draw over the processed image, depth-tested against the scene.
		_post.RenderPriority = (int)Material.RenderPriorityMin; _postIds.RenderPriority = (int)Material.RenderPriorityMin;
		_artQuad = MakeQuad(_post, ArtLayer); _artCam.AddChild(_artQuad);
		_idsQuad = MakeQuad(_postIds, IdsLayer); _idsCam.AddChild(_idsQuad);

		var layer = new CanvasLayer { Name = "DR_Present", Layer = CanvasLayerIndex };
		AddChild(layer);
		_present = new ShaderMaterial { Shader = GD.Load<Shader>(DwarfMaterials.ShaderDir + "present.gdshader") };
		_rect = new TextureRect
		{
			Name = "DR_PresentRect", Texture = _art.GetTexture(), Material = _present,
			ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale,
			MouseFilter = Control.MouseFilterEnum.Ignore, TextureFilter = CanvasItem.TextureFilterEnum.Nearest,
		};
		_rect.SetAnchorsPreset(Control.LayoutPreset.FullRect);
		layer.AddChild(_rect);
		_present.SetShaderParameter("color_tex", _art.GetTexture());
		_present.SetShaderParameter("ids_tex", _ids.GetTexture());
		if (IdsFromArtPass)
		{
			var fx = new IdsEffect();
			if (fx.Ready)
			{
				_idsFx = fx;
				_artCam.Compositor = new Compositor { CompositorEffects = new Godot.Collections.Array<CompositorEffect> { fx } };
				_present.SetShaderParameter("ids_tex", fx.Texture);
			}
		}
		_present.SetShaderParameter("glyph_tex", GlyphAtlas.Texture);

		if (CreateTuningPanel) AddChild(new SettingsPanel { Renderer = this });
		ApplySettings();
	}

	SubViewport MakeViewport(string name, World3D world, bool hdr)
	{
		var vp = new SubViewport
		{
			Name = name, World3D = world, Size = new Vector2I(64, 64),
			RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
			Msaa3D = Viewport.Msaa.Disabled, ScreenSpaceAA = Viewport.ScreenSpaceAAEnum.Disabled,
			UseTaa = false, UseDebanding = false, UseHdr2D = hdr, Scaling3DScale = 1f,
			TransparentBg = false, GuiDisableInput = true, HandleInputLocally = false,
		};
		AddChild(vp);
		return vp;
	}

	static MeshInstance3D MakeQuad(ShaderMaterial mat, int layer) => new()
	{
		Mesh = new QuadMesh { Size = new Vector2(2, 2) }, MaterialOverride = mat, Layers = Bit(layer),
		ExtraCullMargin = 16384f, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
	};

	/// <summary>Camera environment for the art/ids passes: your environment, but with a Linear tonemap,
	/// exposure 1 and no glow/adjustments, so the palette and ids come out exact.</summary>
	static Godot.Environment BuildEnvironment(Godot.Environment src)
	{
		var e = src != null ? (Godot.Environment)src.Duplicate() : new Godot.Environment();
		e.TonemapMode = Godot.Environment.ToneMapper.Linear;
		e.TonemapExposure = 1f;
		e.GlowEnabled = false;
		e.AdjustmentEnabled = false;
		return e;
	}

	void SyncEnv()
	{
		var src = GetViewport().FindWorld3D()?.Environment;
		if (src == null || _envOverride == null) return;
		_envOverride.BackgroundMode = src.BackgroundMode; _envOverride.BackgroundColor = src.BackgroundColor; _envOverride.Sky = src.Sky;
		_envOverride.BackgroundEnergyMultiplier = src.BackgroundEnergyMultiplier;
		_envOverride.AmbientLightSource = src.AmbientLightSource; _envOverride.AmbientLightColor = src.AmbientLightColor;
		_envOverride.AmbientLightEnergy = src.AmbientLightEnergy; _envOverride.AmbientLightSkyContribution = src.AmbientLightSkyContribution;
		_envOverride.FogEnabled = src.FogEnabled; _envOverride.FogLightColor = src.FogLightColor; _envOverride.FogDensity = src.FogDensity;
	}

	static Vector3 V3(Color c) => new(c.R, c.G, c.B);

	/// <summary>Push all settings to the shaders. Call after changing Settings from code.</summary>
	public void ApplySettings()
	{
		var s = Settings;
		DwarfMaterials.Apply(s);

		if (_lutKey != (s.Palette, s.PaletteSize))
		{
			var (tex, spread) = PaletteLut.Bake(s.Palette, s.PaletteSize, _lut);
			_lut = tex; _lutKey = (s.Palette, s.PaletteSize);
			_post.SetShaderParameter("palette_lut", _lut);
			_post.SetShaderParameter("dither_spread", spread);
		}
		var p = _post;
		p.SetShaderParameter("reverse_z", s.ReverseZ);
		p.SetShaderParameter("outline_on", s.OutlinesEnabled);
		p.SetShaderParameter("outline_outer", s.OuterSilhouette);
		p.SetShaderParameter("outline_inner", s.InnerCrease);
		p.SetShaderParameter("depth_threshold", s.DepthThreshold);
		p.SetShaderParameter("normal_threshold", s.NormalThreshold);
		p.SetShaderParameter("outline_width", (float)s.OutlineWidth);
		p.SetShaderParameter("outline_color", V3(s.OutlineColour));
		p.SetShaderParameter("foliage_outline", (float)(int)s.FoliageOutlines);
		p.SetShaderParameter("sat", s.Saturation);
		p.SetShaderParameter("contrast", s.Contrast);
		p.SetShaderParameter("bright", s.Brightness);
		p.SetShaderParameter("fog_amount", s.DepthFog);
		p.SetShaderParameter("fog_color", V3(s.FogColour));
		p.SetShaderParameter("wobble", s.PaintWobble);
		p.SetShaderParameter("edge_darken", s.WatercolourEdges);
		p.SetShaderParameter("hatch", s.InkHatching);
		p.SetShaderParameter("paper", V3(s.PaperColour));
		p.SetShaderParameter("tone_mix", s.Duotone);
		p.SetShaderParameter("tone_a", V3(s.DuotoneDark));
		p.SetShaderParameter("tone_b", V3(s.DuotoneLight));
		p.SetShaderParameter("grain", s.Grain);
		p.SetShaderParameter("grain_anim", s.AnimatedGrain ? 1f : 0f);
		p.SetShaderParameter("palette_on", s.PaletteEnabled);
		p.SetShaderParameter("dither_amount", s.Dither);
		p.SetShaderParameter("bayer_size", (float)(int)s.DitherPattern);
		_postIds.SetShaderParameter("reverse_z", s.ReverseZ);

		var u = _present;
		u.SetShaderParameter("crt", s.Crt);
		u.SetShaderParameter("vignette", s.Vignette);
		u.SetShaderParameter("density_gamma", s.GlyphDensity);
		u.SetShaderParameter("invert", s.InvertDensity ? 1f : 0f);
		u.SetShaderParameter("color_amt", s.SceneColourVsMono);
		u.SetShaderParameter("bg_tint", s.BackgroundTint);
		u.SetShaderParameter("boost", s.GlyphBrightness);
		u.SetShaderParameter("edges_on", s.EdgeStrokes ? 1f : 0f);
		u.SetShaderParameter("edge_thr", s.EdgeThreshold);
		u.SetShaderParameter("materials_on", s.PerSurfaceSymbols ? 1f : 0f);
		u.SetShaderParameter("match_amt", s.BrightnessMatch);
		u.SetShaderParameter("soft", s.DissolveCrossfade);
		u.SetShaderParameter("mono_color", V3(s.MonoGlyphColour));
		u.SetShaderParameter("bg_color", V3(s.AsciiBackground));

		if (!Mathf.IsEqualApprox(_lastRounding, s.EdgeRounding) || !Mathf.IsEqualApprox(_lastCards, s.CardSize))
		{
			bool first = _lastRounding < 0;
			_lastRounding = s.EdgeRounding; _lastCards = s.CardSize;
			if (!first) MeshSettingsChanged?.Invoke();
		}
	}

	public override void _Process(double delta)
	{
		if (SyncEnvironment) SyncEnv();
		var s = Settings;
		Vector2 screen = GetViewport().GetVisibleRect().Size;
		float W = screen.X, H = screen.Y;
		bool ortho = _game.Projection == Camera3D.ProjectionType.Orthogonal;
		var gt = _game.GlobalTransform;
		Vector3 fwd = -gt.Basis.Z.Normalized();

		// ---- Focus + zoom (1 = reference view, >1 zoomed in) ----------------------------
		Vector3 focus;
		if (FocusOverride.HasValue) focus = FocusOverride.Value;
		else if (Mathf.Abs(fwd.Y) > 1e-4f && (s.FocusPlaneY - gt.Origin.Y) / fwd.Y > 0) focus = gt.Origin + fwd * ((s.FocusPlaneY - gt.Origin.Y) / fwd.Y);
		else focus = gt.Origin + fwd * s.ReferenceDistance;
		float dist = Mathf.Max(0.01f, (focus - gt.Origin).Length());
		float zoomF = ZoomOverride ?? (ortho ? s.ReferenceOrthoSize / Mathf.Max(0.001f, _game.Size) : s.ReferenceDistance / dist);
		Zoom = zoomF;

		// ---- ASCII zoom logic (same as the prototype) -------------------------------------
		bool asciiIn = s.AsciiMode is AsciiMode.WhenZoomedIn or AsciiMode.ZoomedInAndOut;
		bool asciiOut = s.AsciiMode is AsciiMode.WhenZoomedOut or AsciiMode.ZoomedInAndOut;
		float farK = 0f;
		if (asciiOut)
		{
			float hi = Mathf.Max(s.ZoomOutStart, s.ZoomOutFullyText + 0.01f), lo = Mathf.Min(s.ZoomOutFullyText, hi - 0.01f);
			farK = Mathf.Clamp(Mathf.Log(hi / zoomF) / Mathf.Log(hi / lo), 0f, 1f);
		}
		float ps = Mathf.Max(1f, Mathf.Round(s.PixelSize));
		if (s.AsciiMode == AsciiMode.Always) ps = Mathf.Max(ps, s.AlwaysCharSize);
		float psF = farK > 0 ? ps * Mathf.Pow(Mathf.Max(1f, s.ZoomOutCharSize / ps), farK) : ps;   // far view: coarser pixels
		// Zoomed in: past PixelGrowStart the pixels grow (by PixelGrowth of the zoom) up to MaxPixelSize, then detail returns.
		float grow = zoomF > s.PixelGrowStart ? Mathf.Pow(zoomF / s.PixelGrowStart, Mathf.Clamp(s.PixelGrowth, 0f, 1f)) : 1f;
		float ppsWant = Mathf.Max(psF, Mathf.Min(psF * grow, s.MaxPixelSize));

		// ---- Scale steps: world units per art pixel, held between steps -----------------------
		// The art is only redrawn at a new scale once the wanted one is a step away; in between the present pass scales
		// the finished picture, so a zoom doesn't make every pixel crawl (or resize the render targets every frame).
		float viewH = ortho ? _game.Size : 2f * dist * Mathf.Tan(Mathf.DegToRad(_game.Fov) * 0.5f);   // world height on screen at the focus
		float wptWant = Mathf.Max(1e-4f, viewH * ppsWant / H);
		float step = Mathf.Max(1f, s.ZoomStep);
		bool stepped = step > 1.001f;
		float wpt = wptWant;
		if (stepped)
		{
			// Steps only ever make pixels bigger than asked (texels at least wptWant), never smaller: smaller pixels meant
			// an art target bigger than the screen (pixel size 1 rendered ~4x the screen's pixels). A step is kept until
			// the wanted scale passes it, or falls more than a step (and a bit) below it.
			float lk = Mathf.Log(wptWant) / Mathf.Log(step);
			if (_scaleStep == int.MinValue || !Mathf.IsEqualApprox(_stepBase, step) || lk > _scaleStep + 1e-4f || lk < _scaleStep - 1.15f)
			{ _scaleStep = Mathf.CeilToInt(lk - 1e-4f); _stepBase = step; }
			wpt = Mathf.Pow(step, _scaleStep);
		}
		else _scaleStep = int.MinValue;
		float pps = wpt * H / viewH;                                  // screen pixels per art pixel this frame
		TexelWorld = wpt; PixelScreen = pps;

		// ---- Art resolution (a texel of margin each side; even, so the centre is a texel corner) ------------
		// Within a step the target is sized for the smallest pixels the step shows (the asked size), so zooming doesn't
		// resize it; it shrinks again once it is well over what the screen needs.
		static int Even(float v) { int i = Mathf.CeilToInt(v); return i + (i & 1); }
		int needW = Even(W / pps) + 2, needH = Even(H / pps) + 2;
		int fitW = Even(W / Mathf.Max(1f, Mathf.Min(pps, ppsWant))) + 2;
		bool oversized = _lw > fitW * 5 / 4 + 4;
		if (stepped ? (needW > _lw || needH > _lh || _scaleStep != _allocStep || oversized) : (needW != _lw || needH != _lh))
		{
			float alloc = stepped ? Mathf.Max(1f, Mathf.Min(pps, ppsWant)) : pps;
			_lw = Mathf.Max(needW, Even(W / alloc) + 2); _lh = Mathf.Max(needH, Even(H / alloc) + 2);
			_allocStep = _scaleStep;
			_art.Size = new Vector2I(_lw, _lh); _ids.Size = new Vector2I(_lw, _lh);
		}
		int lw = _lw, lh = _lh;

		// ---- Render camera: copy, pixel-snap ---------------------------------------------------
		// The grid is anchored at a world point, so panning moves whole texels across it (world-locked pixels and dither).
		// A turn or a new scale re-anchors it at the pivot, keeping the running whole-texel count, so the dither phase
		// doesn't jump and the middle of the view holds still.
		var rt = gt;
		Vector3 right = rt.Basis.X.Normalized(), up = rt.Basis.Y.Normalized();
		if (!_gridSet || !SameBasis(rt.Basis, _lastBasis) || !Mathf.IsEqualApprox(wpt, _lastWpt))
		{
			_gridBase = new Vector2(Mod(_gridBase.X + _lastGrid.X, 8192), Mod(_gridBase.Y + _lastGrid.Y, 8192));
			_lastGrid = Vector2.Zero;
			_gridAnchor = focus;
			_gridSet = true;
		}
		_lastBasis = rt.Basis; _lastWpt = wpt;
		Vector2 sub = Vector2.Zero, grid = Vector2.Zero;
		if (s.CameraSnapping)
		{
			Vector3 rel = rt.Origin - _gridAnchor;
			float pr = rel.Dot(right) / wpt, pu = rel.Dot(up) / wpt;
			float sr = Mathf.Round(pr), su = Mathf.Round(pu);
			rt.Origin += right * (sr - pr) * wpt + up * (su - pu) * wpt;
			sub = new Vector2(pr - sr, -(pu - su));                      // texture axes: x right, y down
			grid = new Vector2(sr, -su);
		}
		_lastGrid = grid;
		Vector2 total = _gridBase + grid;
		Vector2 ditherOff = new(Mod(total.X, 8), Mod(total.Y, 8)), offFull = new(Mod(total.X, 4096), Mod(total.Y, 4096));
		foreach (var c in new[] { _artCam, _idsCam })
		{
			c.GlobalTransform = rt;
			c.KeepAspect = Camera3D.KeepAspectEnum.Height;
			c.Near = _game.Near; c.Far = _game.Far;
			if (ortho) { c.Projection = Camera3D.ProjectionType.Orthogonal; c.Size = lh * wpt; }
			else { c.Projection = Camera3D.ProjectionType.Perspective; c.Fov = Mathf.RadToDeg(2f * Mathf.Atan(lh * wpt / (2f * dist))); }
		}
		DwarfMaterials.SetFoliageScreenOffset(ditherOff);

		// ---- Post uniforms --------------------------------------------------------------------
		_post.SetShaderParameter("texel_world", ortho ? wpt : wpt / dist);
		_post.SetShaderParameter("is_ortho", ortho ? 1f : 0f);
		_post.SetShaderParameter("fog_ref", dist);
		_post.SetShaderParameter("dither_offset", ditherOff);

		// ---- ASCII amount + present uniforms ---------------------------------------------------
		static float S01(float x) { x = Mathf.Clamp(x, 0f, 1f); return x * x * (3 - 2 * x); }
		float inK = (asciiIn && zoomF > s.ZoomInStart) ? Mathf.Log(zoomF / s.ZoomInStart) / Mathf.Log(Mathf.Max(1.05f, s.ZoomInLength)) : 0f;
		float amt = s.AsciiMode == AsciiMode.Always ? 1f : Mathf.Max(S01(inK), S01(farK));
		AsciiAmount = amt;
		FarViewIsText = farK > 0 && amt >= 0.999f;
		float style = ((farK > 0 ? s.ZoomedOutSymbols : s.ZoomedInSymbols) == GlyphStyle.ObjectSymbols) ? 1f : 0f;
		if (_idsFx != null)
		{
			_idsFx.Enabled = (amt > 0 || KeepIds) && !DevNoIds;
			_idsFx.Resize(new Vector2I(lw, lh));
			_idsFx.SetCamera(_artCam, rt, s.ReverseZ);
		}
		_ids.RenderTargetUpdateMode = (amt > 0 || KeepIds) && !DevNoIds && (_idsFx == null || DevBothIds) ? SubViewport.UpdateMode.Always : SubViewport.UpdateMode.Disabled;

		var u = _present;
		u.SetShaderParameter("low_res", new Vector2(lw, lh));
		u.SetShaderParameter("screen_size", new Vector2(W, H));
		u.SetShaderParameter("pps", pps);
		u.SetShaderParameter("sub", sub);
		SubTexel = sub;
		u.SetShaderParameter("glyph_amt", amt);
		u.SetShaderParameter("off_full", offFull);
		u.SetShaderParameter("style", style);
		u.SetShaderParameter("is_ortho", ortho ? 1f : 0f);

		// ---- Shadows off in the all-text far view ------------------------------------------------
		// ... and once a pixel covers more than ShadowsUpTo tiles (with a little hysteresis).
		_shadowsFar = s.ShadowsUpTo > 0 && wpt > s.ShadowsUpTo * (_shadowsFar ? 0.85f : 1f);
		if (_sun != null) _sun.ShadowEnabled = s.SunShadows && !(FarViewIsText && s.SkipShadowsWhenAllText) && !_shadowsFar;
		if (ControlLighting) UpdateLighting(s);
		WaterLit = new Vector3(-1, -1, -1);
		if (WaterAlbedo is { } wa)
		{
			var lit = LitFlat(wa, s);
			WaterLit = lit;
			_post.SetShaderParameter("water_lit", lit);
			WaterBody?.SetShaderParameter("water_lit", lit);
			if (WaterShadow is { } ws)
			{
				// Water in shade: as the toon lights a face in shadow (the ambient alone), on the same palette and dither.
				ws.SetShaderParameter("water_shade", LitFlat(wa, s, sun: false));
				ws.SetShaderParameter("dither_offset", ditherOff);
				ws.SetShaderParameter("palette_on", s.PaletteEnabled);
				if (_lut != null) ws.SetShaderParameter("palette_lut", _lut);
			}
		}

		// ---- Marker priority (dwarves etc.) ----------------------------------------------------
		int n = 0;
		if (amt > 0 && s.DwarfsAlwaysShow && (farK > 0 || style > 0.5f))
		{
			var inv = _artCam.GlobalTransform.AffineInverse();
			foreach (var node in GetTree().GetNodesInGroup(AsciiMarker.Group))
			{
				if (n >= 64) break;
				if (node is not AsciiMarker m || !m.Visible || !m.IsVisibleInTree()) continue;
				var pos = m.GlobalPosition;
				if (_artCam.IsPositionBehind(pos)) continue;
				Vector2 px = _artCam.UnprojectPosition(pos);
				if (px.X < 0 || px.Y < 0 || px.X >= lw || px.Y >= lh) continue;
				float depth = -(inv * pos).Z;
				_markers[n] = new Vector4(px.X, px.Y, depth, m.GlyphGroup);
				_markerCols[n] = V3(m.GlyphColour);
				n++;
			}
			u.SetShaderParameter("markers", _markers);
			u.SetShaderParameter("marker_colors", _markerCols);
		}
		u.SetShaderParameter("marker_count", n);
	}


	/// <summary>Dev (with <see cref="DevBothIds"/>): how far the art-pass ids differ from the old ids viewport's, per channel.</summary>
	public string CompareIds()
	{
		if (_idsFx?.Read() is not { } a) return "no ids effect";
		var b = _ids.GetTexture().GetImage();
		if (b.GetSize() != a.GetSize()) return $"sizes differ: {a.GetSize()} vs {b.GetSize()}";
		int w = a.GetWidth(), h = a.GetHeight(), idDiff = 0, hashDiff = 0, skyDiff = 0, n = 0;
		double depthErr = 0;
		var sample = new System.Text.StringBuilder();
		for (int y = 1; y < h - 1; y++)
		for (int x = 1; x < w - 1; x++)
		{
			Color ca = a.GetPixel(x, y), cb = b.GetPixel(x, y);
			n++;
			if ((ca.G <= 0) != (cb.G <= 0)) { skyDiff++; continue; }
			if (cb.G <= 0) continue;
			if (Mathf.RoundToInt(ca.R * 255) != Mathf.RoundToInt(cb.R * 255)) idDiff++;
			if (Mathf.Abs(ca.B - cb.B) > 0.0015f) hashDiff++;
			depthErr = Math.Max(depthErr, Mathf.Abs(ca.G - cb.G) / Mathf.Max(1f, cb.G));
			if (sample.Length < 300 && (x + y * w) % 9973 == 0) sample.Append($" ({ca.R * 255:0},{ca.G:0.0},{ca.B:0.000})/({cb.R * 255:0},{cb.G:0.0},{cb.B:0.000})");
		}
		return $"{w}x{h}: sky differs {skyDiff * 100.0 / n:0.00}%, id {idDiff * 100.0 / n:0.00}%, tile hash {hashDiff * 100.0 / n:0.00}%, worst depth {depthErr * 100:0.00}%; new/old:{sample}";
	}

	static float Smooth(float a, float b, float x) { x = Mathf.Clamp((x - a) / (b - a), 0f, 1f); return x * x * (3 - 2 * x); }
	static Color Hex(string h) => Color.FromHtml(h);

	/// <summary>
	/// The diorama's sun (updateSun): angle 0 sunrise, 90 noon, 180 sunset, beyond that night (a dim blue moon from the
	/// other side). Warmth tints it from white to amber, and a low sun goes orange; ambient light and the sky follow.
	/// The sun travels in the vertical plane of the scene sun's original heading, so the default angle keeps its side.
	/// </summary>
	void UpdateLighting(DwarfRenderSettings s)
	{
		if (_sun == null) return;
		if (!_sunAxisSet)
		{
			var fwd = -_sun.GlobalTransform.Basis.Z;                   // where its light travels
			var h = new Vector3(-fwd.X, 0, -fwd.Z);                      // towards the sun, horizontally
			_sunAxis = h.LengthSquared() > 1e-6f ? h.Normalized() : Vector3.Right;
			_skyDay = GetViewport().FindWorld3D()?.Environment?.BackgroundColor ?? Hex("#e6d2a4");
			_sunAxisSet = true;
		}
		float angle = s.DayNightCycle && TimeOfDay is { } t ? t * 360f - 90f : s.SunAngle;
		float r = Mathf.DegToRad(angle), sinE = Mathf.Sin(r);
		var dir = (_sunAxis * Mathf.Cos(r) + Vector3.Up * sinE).Normalized();
		float day = Smooth(-0.08f, 0.2f, sinE), low = (1 - Smooth(0.05f, 0.55f, sinE)) * day;
		Daylight = day;
		Dusk = low;
		Color lc;
		if (sinE >= 0) lc = Hex("#fff4e0").Lerp(Hex("#ffb868"), s.SunWarmth).Lerp(Hex("#ff8048"), low * 0.7f) * (day * 1.05f);
		else { dir = -dir; lc = Hex("#7080b0") * (0.45f * Smooth(0, 0.25f, -sinE)); }
		lc.A = 1;
		var up = Mathf.Abs(dir.Y) > 0.98f ? Vector3.Forward : Vector3.Up;
		_sun.GlobalTransform = new Transform3D(Basis.LookingAt(-dir, up), _sun.GlobalPosition);
		_sun.LightColor = lc;
		if (_envOverride == null) return;
		var dayAmb = Hex("#c8c4b8").Lerp(Hex("#e0c098"), s.SunWarmth);
		var amb = Hex("#3a4466").Lerp(dayAmb, day).Lerp(Hex("#e09a70"), low * 0.4f);
		_envOverride.AmbientLightSource = Godot.Environment.AmbientSource.Color;
		_envOverride.AmbientLightColor = amb;
		_envOverride.AmbientLightEnergy = s.Ambient * 1.1f;
		_envOverride.BackgroundColor = Hex("#1c1a2a").Lerp(_skyDay, day).Lerp(Hex("#e8945c"), low * 0.75f);
	}
	/// <summary>
	/// The colour a sunlit, upward-facing surface of this albedo (sRGB) shows now, linear, as dr_toon lights it: banded sun
	/// N.L plus the ambient. The post pass tints clear water with it (WaterAlbedo), so near water matches the far blocks'
	/// opaque water at every hour.
	/// </summary>
	Vector3 LitFlat(Color albedo, DwarfRenderSettings s, bool sun = true)
	{
		var a = albedo.SrgbToLinear();
		var light = new Vector3(0, 0, 0);
		if (sun && _sun != null && _sun.Visible)
		{
			float ndl = Mathf.Max(0f, _sun.GlobalTransform.Basis.Z.Y); // towards the sun, against straight up
			float bands = Mathf.Max(1f, s.ShadingBands);
			float band = Mathf.Clamp(Mathf.Floor(ndl * bands + 0.5f) / bands, 0f, 1f);
			var lc = _sun.LightColor.SrgbToLinear();
			light += new Vector3(lc.R, lc.G, lc.B) * _sun.LightEnergy * band;
		}
		var env = _envOverride ?? GetViewport()?.FindWorld3D()?.Environment;
		if (env != null && env.AmbientLightSource == Godot.Environment.AmbientSource.Color)
		{
			var amb = env.AmbientLightColor.SrgbToLinear();
			light += new Vector3(amb.R, amb.G, amb.B) * env.AmbientLightEnergy;
		}
		return new Vector3(a.R * light.X, a.G * light.Y, a.B * light.Z);
	}

	/// <summary>Clear water's colour (sRGB albedo, as the far blocks draw water); null leaves the post pass's own blues.</summary>
	public Color? WaterAlbedo { get; set; }

	/// <summary>Clear water's colour as lit now (linear), as the post pass draws it; x < 0 while there is no clear water.</summary>
	public Vector3 WaterLit { get; private set; } = new(-1, -1, -1);

	/// <summary>Clear water's shadow pass (water_shadow_dr.gdshader), kept in step with the water's light, palette and dither.</summary>
	public ShaderMaterial WaterShadow { get; set; }
	/// <summary>The water surfaces' own material: given the lit water colour (its cross-section at the edge of the world).</summary>
	public ShaderMaterial WaterBody { get; set; }

	static float Mod(float a, float m) => ((a % m) + m) % m;
	static bool SameBasis(Basis a, Basis b) => a.X.IsEqualApprox(b.X) && a.Y.IsEqualApprox(b.Y) && a.Z.IsEqualApprox(b.Z);
}

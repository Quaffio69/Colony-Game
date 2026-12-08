// Building reveal (BuildingReveal.cs): hovering or selecting a room lifts away everything over its storey: the storeys
// above, their furniture and folk, and the roofs. Each thing above rises (a storey's worth of gap per storey, an exploded
// view) while it dissolves in an ordered dither, and settles back the same way. Two slots, so one building can
// settle back while the next one opens.
//
// A thing is tested by its anchor: an instance's or node's origin (walls, floor plates, furniture, colonists), or a
// roof's base level. So a whole wall or table goes, never half of one. The boxes are global shader parameters
// (project.godot [shader_globals]), set once a frame by BuildingReveal.
//   reveal_lo_* / reveal_hi_*: the box (Godot world space); its floor is the top of the storey being looked into.
//   reveal_*: 0 = untouched .. 1 = fully lifted and gone.

global uniform vec3 reveal_lo_a;
global uniform vec3 reveal_hi_a;
global uniform float reveal_a;
global uniform vec3 reveal_lo_b;
global uniform vec3 reveal_hi_b;
global uniform float reveal_b;

const float REVEAL_GAP = 0.6; // levels each storey rises per storey up, at full reveal

void reveal_slot(vec3 anchor, vec3 lo, vec3 hi, float t, inout float amount, inout float lift) {
	if (t <= 0.0 || any(lessThanEqual(anchor, lo)) || any(greaterThanEqual(anchor, hi))) {
		return;
	}
	float storey = floor(anchor.y - lo.y) + 1.0;
	amount += t;
	lift = max(lift, t * REVEAL_GAP * storey);
}

// How far the thing anchored at `anchor` is revealed away (0..1), and how far up it has lifted (world units).
// Summed over the slots: moving between storeys of one building, one opens as the other settles (their eased
// amounts add up to 1), so what both lift away (the roof) stays away instead of flickering back mid-way.
float reveal_amount(vec3 anchor, out float lift) {
	float amount = 0.0;
	lift = 0.0;
	reveal_slot(anchor, reveal_lo_a, reveal_hi_a, reveal_a, amount, lift);
	reveal_slot(anchor, reveal_lo_b, reveal_hi_b, reveal_b, amount, lift);
	return min(amount, 1.0);
}

// True where a fragment of something revealed `amount` away is dissolved (4x4 ordered dither; it starts to thin
// once it has risen a little, and is all gone at 1).
bool reveal_gone(float amount, vec2 frag) {
	if (amount <= 0.0) {
		return false;
	}
	ivec2 p = ivec2(mod(frag, 4.0));
	int i = p.x + p.y * 4;
	float bayer[16] = float[16](0.0, 8.0, 2.0, 10.0, 12.0, 4.0, 14.0, 6.0, 3.0, 11.0, 1.0, 9.0, 15.0, 7.0, 13.0, 5.0);
	return smoothstep(0.15, 1.0, amount) * 16.0 > bayer[i] + 0.5;
}

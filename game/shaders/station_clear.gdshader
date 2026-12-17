// Station models, see-through parts: glass, liquids, falling water (see station.gdshaderinc).
shader_type spatial;
render_mode cull_back, blend_mix, depth_draw_never;

#define CLEAR
#include "res://shaders/station.gdshaderinc"

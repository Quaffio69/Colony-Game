// Station models, see-through parts, in the Dwarf Render look (see station.gdshaderinc).
shader_type spatial;
render_mode cull_back, blend_mix, depth_draw_never;

#define CLEAR
#define DR
#include "res://shaders/station.gdshaderinc"

// Station painted props: alpha-tested, upright billboards (see station_sprite.gdshaderinc).
shader_type spatial;
render_mode unshaded, cull_disabled, skip_vertex_transform, shadows_disabled;

#define CUT
#include "res://shaders/station_sprite.gdshaderinc"

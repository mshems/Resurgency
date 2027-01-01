shader_type spatial;
#include "res://look/air.gdshaderinc"
// Clothes: dyed by the vertex color, with folds and wear from one picture and a weave laid on by where a point is at rest.
uniform sampler2D folds : filter_linear_mipmap_anisotropic;      // red and green tilt the surface, blue is how much dye is left
uniform sampler2D weave_c : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D weave_n : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D blend : filter_linear_mipmap, repeat_enable;
uniform vec3 dust : source_color = vec3(0.6, 0.5, 0.36);
varying vec3 rest;
varying vec3 facing;

void vertex() {
	rest = CUSTOM0.xyz;
	facing = CUSTOM1.xyz;
}

void fragment() {
	vec3 a = abs(facing);
	vec2 at = a.x > a.z ? rest.zy : rest.xy;
	vec4 f = texture(folds, UV);
	vec3 weave = texture(weave_c, at / 0.3).rgb / textureLod(weave_c, vec2(0.5), 10.0).rgb;
	vec4 fine = texture(weave_n, at / 0.3), patches = texture(blend, at / 0.9), wide = texture(blend, at.yx / 2.1 + 0.3);
	vec3 base = COLOR.rgb * f.b * mix(vec3(1.0), weave, 0.8) * mix(0.8, 1.12, patches.r);
	// Dirt climbs from the boots and gathers on knees and elbows. Only a little: bleached to the knee, a leg reads as two pieces.
	float dirt = smoothstep(0.5, 0.02, rest.y + COLOR.a) * 0.16 + 0.12 * smoothstep(0.45, 0.8, wide.g);
	ALBEDO = mix(base, dust * mix(0.7, 1.0, patches.g), dirt * mix(0.6, 1.0, wide.r));
	ROUGHNESS = 0.95;
	vec2 air = sky_at((INV_VIEW_MATRIX * vec4(VERTEX, 1.0)).xyz, vec3(0.0));
	AO = air.x;
	EMISSION = ALBEDO * sun_bounce * air.y;
	SPECULAR = 0.2;
	// The picture's own directions on the surface, worked out here so the mesh needs none.
	vec3 px = dFdx(VERTEX), py = dFdy(VERTEX), n = normalize(NORMAL);
	vec2 ux = dFdx(UV), uy = dFdy(UV);
	vec3 along = cross(py, n) * ux.x + cross(n, px) * uy.x, down = cross(py, n) * ux.y + cross(n, px) * uy.y;
	float size = inversesqrt(max(max(dot(along, along), dot(down, down)), 1e-20));
	vec2 tilt = (f.rg * 2.0 - 1.0) * vec2(1.0, -1.0) * 1.5 + (fine.rg * 2.0 - 1.0) * 0.3;
	NORMAL = normalize(n - (along * tilt.x + down * tilt.y) * size * (FRONT_FACING ? -1.0 : 1.0));
}

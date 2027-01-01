// Light that reaches a spot from the sky and off sunlit ground, worked out ahead for a whole map. Red is the share of sky, green is light off other surfaces.
global uniform sampler3D sky_light : filter_linear, repeat_disable;
global uniform vec3 sky_from;       // the corner of the map it covers
global uniform vec3 sky_size;       // and its size, or 0 when the map has none
global uniform vec3 sun_bounce : source_color;
global uniform vec4 wind;           // where it blows toward, its strength, and the time it has blown

vec2 sky_at(vec3 world, vec3 out_way) {
	if (sky_size.x < 1.0) return vec2(1.0, 0.0);
	vec3 at = (world + out_way * 0.7 - sky_from) / sky_size;
	return at.y > 1.0 ? vec2(1.0, 0.0) : texture(sky_light, clamp(at, 0.0, 1.0)).rg;
}

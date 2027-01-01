shader_type sky;
// A dusty sky: haze that glows round the sun, thin high cloud, and bare hills far off.
uniform sampler2D blend : filter_linear_mipmap, repeat_enable;
uniform vec3 top : source_color;
uniform vec3 horizon : source_color;
uniform vec3 low : source_color;        // what lies below the horizon
uniform vec3 sun : source_color;
uniform float glow = 1.0;
uniform float cloud = 0.5;
uniform vec3 hill : source_color;

float range(float around, float scale, float seed) {
	return texture(blend, vec2(around * scale, seed)).r * 0.6 + texture(blend, vec2(around * scale * 3.0, seed + 0.31)).g * 0.28 + texture(blend, vec2(around * scale * 11.0, seed + 0.7)).b * 0.07;
}

void sky() {
	vec3 d = EYEDIR;
	float up = max(d.y, 0.0);
	float near = LIGHT0_ENABLED ? max(dot(d, LIGHT0_DIRECTION), 0.0) : 0.0;
	vec3 c = mix(horizon, top, 1.0 - exp(-up * 4.2));
	// Haze lights up toward the sun, most of all low down.
	float haze = exp(-up * 5.5);
	c += sun * glow * (0.34 * pow(near, 5.0) * (0.35 + 0.65 * haze) + 0.55 * pow(near, 60.0) + 1.6 * pow(near, 700.0));
	if (d.y > 0.015) {
		vec2 at = d.xz / (d.y + 0.12);
		float thin = texture(blend, at * vec2(0.03, 0.075) + 0.2).r * 0.55 + texture(blend, at * vec2(0.1, 0.24) + 0.6).g * 0.3 + texture(blend, at * vec2(0.33, 0.7)).b * 0.15;
		float veil = smoothstep(0.5, 0.88, thin) * smoothstep(0.015, 0.2, d.y);
		c = mix(c, mix(horizon * 1.15, sun, 0.3) + sun * glow * 0.7 * pow(near, 8.0), veil * cloud);
	}
	float around = atan(d.x, d.z) / 6.28318 + 0.5;
	float far_hill = 0.012 + 0.075 * range(around, 2.0, 0.13), close_hill = -0.004 + 0.055 * range(around, 3.0, 0.57);
	vec3 lit = sun * glow * 0.2 * pow(near, 6.0);
	float w = fwidth(d.y) + 0.0015;
	c = mix(c, mix(horizon, hill, 0.2) + lit, smoothstep(far_hill + w, far_hill - w, d.y));
	c = mix(c, mix(horizon, hill, 0.42) + lit, smoothstep(close_hill + w, close_hill - w, d.y));
	c = mix(c, low, smoothstep(0.0, -0.12, d.y));
	COLOR = c;
}

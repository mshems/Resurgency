shader_type spatial;
render_mode unshaded, depth_test_disabled, cull_disabled, shadows_disabled, fog_disabled;
// Looking through a scope. One sheet across the view at the eyepiece: clear glass with the reticle and the dark edge that slides in
// when the eye is off centre, and everything round it out of focus.
uniform sampler2D screen : hint_screen_texture, filter_linear_mipmap, repeat_disable;
uniform float radius = 0.023;
uniform float aim = 1.0;
uniform vec2 slip = vec2(0.0);      // extra shift of the eye, in lens widths
uniform vec3 mark : source_color = vec3(1.0, 0.16, 0.08);
varying vec3 from;
varying vec3 at;

void vertex() {
	at = VERTEX;
	from = (inverse(MODEL_MATRIX) * vec4(CAMERA_POSITION_WORLD, 1.0)).xyz;
}

float line(float off, float half_wide, float pixel) { return clamp((half_wide - abs(off)) / pixel + 0.5, 0.0, 1.0); }

void fragment() {
	float r = length(at.xy) / radius, soft = fwidth(r);
	// Where this ray points from the sight line. The reticle sits as far away as the target, so it marks it from anywhere behind the glass.
	vec3 ray = at - from;
	vec2 mil = ray.xy / max(-ray.z, 1e-4) * 1000.0;
	float pixel = max(fwidth(mil.x), 1e-4);
	float ink = 0.0;
	// Fine cross with a gap at the middle, steps every two thousandths, and heavy posts toward the edge.
	float thin = max(0.045, pixel * 0.55);
	vec2 a = abs(mil);
	float below = step(mil.y, 0.0);
	ink = max(ink, line(mil.y, thin, pixel) * step(0.9, a.x));
	ink = max(ink, line(mil.x, thin, pixel) * step(0.9, a.y) * below);
	for (int i = 1; i <= 5; i++) {
		float step_at = float(i) * 2.0, wide = i == 5 ? 0.75 : 0.45;
		ink = max(ink, line(a.x - step_at, thin, pixel) * step(a.y, wide));
		ink = max(ink, line(mil.y + step_at, thin, pixel) * step(a.x, wide));
	}
	float heavy = max(0.34, pixel);
	ink = max(ink, line(mil.y, heavy, pixel) * smoothstep(12.0, 12.0 + pixel, a.x));
	ink = max(ink, line(mil.x, heavy, pixel) * smoothstep(12.0, 12.0 + pixel, a.y) * below);
	float spot = length(mil);
	float lit = clamp((max(0.34, pixel * 1.3) - spot) / pixel + 0.5, 0.0, 1.0), halo = exp(-spot * spot * 1.6) * 0.35;
	// The eye's own circle of light. Off centre it slides over the glass the other way.
	vec2 off = -from.xy / radius * 2.6 + slip;
	float shade = smoothstep(0.80, 1.03, length(at.xy / radius - off) + 0.0);
	float rim = smoothstep(0.86, 1.0, r);
	shade = max(shade, rim * 0.9);
	shade = mix(1.0, shade, smoothstep(0.5, 1.0, aim));

	vec2 uv = SCREEN_UV;
	// Glass bends the picture a little near its edge, and the colors by different amounts.
	vec2 bend = (at.xy / radius) * vec2(1.0, -1.0) * pow(min(r, 1.0), 4.0) * 0.006;
	vec3 clear = vec3(textureLod(screen, uv - bend, 0.0).r, textureLod(screen, uv - bend * 0.6, 0.0).g, textureLod(screen, uv - bend * 0.2, 0.0).b);
	clear = mix(clear, clear * vec3(0.96, 1.0, 1.01), 0.7);
	clear = mix(clear, vec3(0.004), ink * 0.94);
	clear = mix(clear, mark * 2.2, lit);
	clear += mark * halo * 0.6;
	clear = mix(clear, vec3(0.003, 0.003, 0.004), shade);
	// A faint blue catch of light on the coating.
	clear += vec3(0.006, 0.01, 0.018) * smoothstep(0.72, 0.97, r) * smoothstep(0.1, 0.9, dot(normalize(at.xy + vec2(1e-5)), vec2(-0.6, 0.8)));

	// Round the scope: soft and darker, more so further out.
	float away = smoothstep(1.0, 1.25, r);
	float lod = mix(0.6, 3.2, away) * aim;
	vec3 blur = vec3(0.0);
	for (int i = 0; i < 8; i++) {
		float turn = float(i) * 0.785398 + 0.3;
		vec2 step_to = vec2(cos(turn), sin(turn) * VIEWPORT_SIZE.x / VIEWPORT_SIZE.y) * 0.006 * away * aim * (i % 2 == 0 ? 1.0 : 0.55);
		blur += textureLod(screen, uv + step_to, lod).rgb;
	}
	blur *= 0.125 * mix(1.0, mix(0.62, 0.3, smoothstep(1.2, 3.4, r)), aim);
	ALBEDO = mix(clear, blur, smoothstep(1.0 - soft, 1.0 + soft, r));
}

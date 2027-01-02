shader_type canvas_item;
render_mode unshaded;
// What is round a scope while the eye is at it: soft and darker, more so further out. It is drawn after the whole view, smoke and all.
uniform sampler2D screen : hint_screen_texture, filter_linear_mipmap, repeat_disable;
uniform vec2 centre = vec2(0.5);    // of the glass, in shares of the screen
uniform float radius = 0.3;         // in shares of its height
uniform float aim = 1.0;

void fragment() {
	float wide = SCREEN_PIXEL_SIZE.y / SCREEN_PIXEL_SIZE.x;
	float r = length((SCREEN_UV - centre) * vec2(wide, 1.0)) / radius, soft = fwidth(r);
	float away = smoothstep(1.0, 1.25, r), lod = mix(0.6, 3.2, away) * aim;
	vec3 blur = vec3(0.0);
	for (int i = 0; i < 8; i++) {
		float turn = float(i) * 0.785398 + 0.3;
		vec2 step_to = vec2(cos(turn), sin(turn) * wide) * 0.006 * away * aim * (i % 2 == 0 ? 1.0 : 0.55);
		blur += textureLod(screen, SCREEN_UV + step_to, lod).rgb;
	}
	COLOR = vec4(blur * 0.125 * mix(1.0, mix(0.8, 0.58, smoothstep(1.2, 3.4, r)), aim), smoothstep(1.0 - soft, 1.0 + soft, r));
}

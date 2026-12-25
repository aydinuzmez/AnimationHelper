// The frames in motions.js are sampled from the tool itself, at 60 fps with its default settings.
const groups = {
  Appear: ["Pop In", "Pop Out", "Drop"],
  Action: ["Jump", "Tap", "Shake"],
  Loop: ["Sway", "Breathe", "Float", "Spin"]
};
const about = {
  "Pop In": "Grows from nothing, a little past its size, and settles.",
  "Pop Out": "Swells a little, then shrinks away.",
  "Drop": "Falls from above, squashes when it lands, and bounces.",
  "Jump": "Jumps with squash and stretch, then takes small bounces.",
  "Tap": "Presses down and springs back, like a button.",
  "Shake": "Moves right and left, less each time.",
  "Sway": "Swings gently to both sides around its pivot.",
  "Breathe": "Gets taller and narrower, then back.",
  "Float": "Drifts up and down around its place.",
  "Spin": "Turns once around at a constant speed."
};
const channels = [
  ["Position X", "--x"], ["Position Y", "--y"], ["Rotation Z", "--z"], ["Scale X", "--x"], ["Scale Y", "--y"]
];
const PIXELS_PER_UNIT = 68;
const REST = 0.6;
const $ = id => document.getElementById(id);
const bird = $("bird"), shadow = $("shadow"), head = $("head"), play = $("play");
let current, elapsed = 0, last = 0;
let playing = !matchMedia("(prefers-reduced-motion: reduce)").matches;

function pose(time) {
  const frames = current.f;
  const at = Math.min(time * 60, frames.length - 1);
  const i = Math.floor(at), next = frames[Math.min(i + 1, frames.length - 1)];
  const [x, y, turn, sx, sy] = frames[i].map((v, c) => v + (next[c] - v) * (at - i));
  // Spin and the pops look right around the middle, the others around the feet.
  const pivot = current.middle ? -48 : 0;
  const px = 260 + x * PIXELS_PER_UNIT, py = 290 - y * PIXELS_PER_UNIT;
  bird.setAttribute("transform", `translate(${px} ${py + pivot}) rotate(${-turn}) scale(${sx} ${sy}) translate(0 ${-pivot})`);
  shadow.setAttribute("rx", Math.max(0, 44 * sx * (1 - y * 0.22)));
  shadow.setAttribute("cx", px);
  const h = Math.min(time / current.len, 1) * 520;
  head.setAttribute("d", `M${h} 0V96`);
}

function drawCurves() {
  const names = [];
  $("lines").innerHTML = channels.map(([name, color], c) => {
    const values = current.f.map(f => f[c]);
    const low = Math.min(...values), high = Math.max(...values);
    if (high - low < 1e-3) return "";
    const dash = c > 2 ? ' stroke-dasharray="5 4"' : "";
    names.push(`<span><i style="background:var(${color})${c > 2 ? ";opacity:.6" : ""}"></i>${name}</span>`);
    const d = values.map((v, i) => `${(i / (values.length - 1) * 520).toFixed(1)} ${(86 - (v - low) / (high - low) * 76).toFixed(1)}`).join("L");
    return `<path d="M${d}" style="stroke:var(${color})"${dash}/>`;
  }).join("");
  $("legend").innerHTML = names.join("");
}

function choose(name) {
  current = MOTIONS[name];
  current.middle = ["Pop In", "Pop Out", "Spin"].includes(name);
  elapsed = 0;
  document.querySelectorAll(".picker button").forEach(b => b.setAttribute("aria-pressed", b.textContent === name));
  $("about").textContent = `${about[name]} ${current.len} s, pasted as ${current.keys} keys.`;
  drawCurves();
  pose(playing ? 0 : current.len * 0.3);
}

function setPlaying(on) {
  playing = on;
  play.textContent = on ? "Pause" : "Play";
  play.setAttribute("aria-label", on ? "Pause the motion" : "Play the motion");
}

function tick(now) {
  const step = Math.min((now - last) / 1000, 0.1);
  last = now;
  if (playing) {
    elapsed = (elapsed + step) % (current.len + (current.loop ? 0 : REST));
    pose(elapsed);
  }
  requestAnimationFrame(tick);
}

for (const [group, names] of Object.entries(groups)) {
  const box = document.createElement("div");
  box.innerHTML = `<p>${group}</p><div>${names.map(n => `<button type="button">${n}</button>`).join("")}</div>`;
  $("picker").append(box);
}
$("picker").addEventListener("click", e => {
  if (e.target.tagName === "BUTTON") choose(e.target.textContent);
});
play.addEventListener("click", () => setPlaying(!playing));
$("copy").addEventListener("click", async () => {
  try {
    await navigator.clipboard.writeText($("url").textContent);
    $("copy").textContent = "Copied";
  } catch {
    getSelection().selectAllChildren($("url"));
    $("copy").textContent = "Selected";
  }
  setTimeout(() => { $("copy").textContent = "Copy"; }, 2000);
});
setPlaying(playing);
choose("Jump");
requestAnimationFrame(now => { last = now; tick(now); });

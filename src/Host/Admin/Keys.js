"use strict";
const $ = id => document.getElementById(id);
const scopes = {
  "tutoring:read":"答疑记录（全部学科）", "tutoring:images":"答疑原图（需答疑记录权限）",
  "students:read":"学生基本信息", "reports:read":"读取报告", "reports:materials":"读取附件",
  "reports:private":"私密证据", "reports:write":"写入报告", "listening:read":"听课记录"
};
const selected = new Map(), subjects = new Map();
let csrf, page = 1;
function element(tag, text, cls = "") {
  const node = document.createElement(tag);
  node.textContent = text;
  node.className = cls;
  return node;
}
function button(text, action) {
  const node = element("button", text);
  node.type = "button";
  node.onclick = action;
  return node;
}
function check(group, name, value, label) {
  const box = element("input", "");
  box.type = "checkbox";
  box.name = name;
  box.value = value;
  const wrapper = element("label", " " + label);
  wrapper.prepend(box);
  $(group).append(wrapper);
}
async function api(path, method = "GET", body) {
  const headers = method === "GET" ? {} : {"X-Studia-CSRF":csrf, "Content-Type":"application/json"};
  const response = await fetch("/admin/keys" + path, {method, headers, body: JSON.stringify(body), cache:"no-store"});
  if (!response.ok) throw Error(response.status === 401 ? "登录已过期，请刷新页面。" :
    response.status === 400 ? "请核对授权范围、到期时间或刷新后重试。" : "请求失败，请稍后重试。");
  return response.status === 204 ? null : response.json();
}
function date(value) { return new Date(value).toLocaleString("zh-CN", {hour12:false}); }
function render(key, names) {
  const card = element("section", ""), row = element("div", "", "row");
  const status = key.revokedAt ? "已撤销" : key.expiresAt && Date.parse(key.expiresAt) <= Date.now() ?
    "已过期" : !key.students.length ? "无授权学生" : "有效";
  row.append(element("h2", key.name), element("span", status, status === "有效" ? "badge" : "badge off"),
    element("span", key.protocols.join(" / ").toUpperCase(), "muted"), element("div", "", "spacer"));
  if (!key.revokedAt) {
    const revoke = button("撤销", async () => {
      if (!confirm("撤销 " + key.name + " 的密钥 " + key.id + "？此操作无法恢复。")) return;
      try { await api("/" + key.id, "DELETE"); await load(page); }
      catch (e) { $("error").textContent = e.message; }
    });
    revoke.className = "danger";
    row.append(revoke);
  }
  const list = element("dl", "");
  const line = (name, value) => list.append(element("dt", name), element("dd", value));
  line("学生", key.students.map(id => (names[id] || "已移除") + " · " + id.slice(0,8)).join("、") || "无");
  line("学科", key.subjects.map(id => subjects.get(id)).join("、"));
  line("权限", key.permissions.map(p => scopes[p]).join("、"));
  line("有效期", date(key.createdAt) + " 至 " + (key.expiresAt ? date(key.expiresAt) : "长期有效"));
  line("最近使用", key.lastUsedAt ? date(key.lastUsedAt) : "尚未使用");
  if (key.revokedAt) line("撤销时间", date(key.revokedAt));
  card.append(row, list, element("small", "ID  " + key.id));
  return card;
}
async function load(n) {
  try {
    const data = await api("?page=" + n);
    $("error").textContent = "";
    page = n;
    $("keys").replaceChildren(...data.items.map(k => render(k, data.names)));
    if (!data.items.length) $("keys").append(element("section", "尚未创建密钥。创建后可在这里查看授权范围和使用时间。"));
    $("prev").disabled = page === 1;
    $("next").disabled = !data.hasMore;
    $("page").textContent = "第 " + page + " 页";
  } catch (e) { $("error").textContent = e.message; }
}
function selection() {
  $("selected").replaceChildren(...[...selected].map(([id, title]) =>
    button(title + " ×", () => { selected.delete(id); selection(); })));
}
async function search(n) {
  const q = $("query").value.trim();
  if (!q) return;
  try {
    const data = await api("/students?q=" + encodeURIComponent(q) + "&page=" + n);
    $("results").replaceChildren();
    for (const student of data.items) {
      const title = student.name + " · 年级 " + student.grade + " · " + student.id.slice(0,8);
      $("results").append(button(title, () => { selected.set(student.id, title); selection(); }));
    }
    if (!data.items.length) $("results").textContent = "未找到匹配的学生";
    if (n > 1) $("results").append(button("上一页", () => search(n-1)));
    if (data.hasMore) $("results").append(button("下一页", () => search(n+1)));
  } catch (e) { $("formError").textContent = e.message; }
}
$("query").onkeydown = e => { if (e.key === "Enter") { e.preventDefault(); search(1); } };
$("search").onclick = () => search(1);
$("prev").onclick = () => load(page-1);
$("next").onclick = () => load(page+1);
$("new").onclick = () => {
  $("issue").reset(); selected.clear(); selection();
  $("results").replaceChildren(); $("formError").textContent = ""; $("editor").showModal();
};
$("cancel").onclick = () => $("editor").close();
$("issue").onsubmit = async e => {
  e.preventDefault();
  const form = new FormData(e.target);
  const data = {name:$("caller").value.trim(), students:[...selected.keys()], protocols:form.getAll("protocol"),
    subjects:form.getAll("subject").map(Number), permissions:form.getAll("permission"),
    expiresAt:$("expiry").value ? new Date($("expiry").value).toISOString() : null};
  if (!data.name || !data.students.length || !data.protocols.length || !data.subjects.length || !data.permissions.length) {
    $("formError").textContent = "请填写名称并选择协议、学生、学科及权限。"; return;
  }
  if (data.permissions.some(p => ["reports:private","reports:materials"].includes(p)) && !data.permissions.includes("reports:read")) {
    $("formError").textContent = "私密证据和附件权限需要同时勾选读取报告。"; return;
  }
  if (data.permissions.includes("tutoring:images") && !data.permissions.includes("tutoring:read")) {
    $("formError").textContent = "答疑原图权限需要同时勾选答疑记录。"; return;
  }
  $("save").disabled = true;
  try {
    const issued = await api("", "POST", data);
    $("editor").close(); $("secret").value = issued.key; $("created").showModal(); await load(1);
  } catch (e) { $("formError").textContent = e.message; }
  finally { $("save").disabled = false; }
};
$("copy").onclick = async () => {
  $("secret").select();
  try { await navigator.clipboard.writeText($("secret").value); $("copy").textContent = "已复制"; }
  catch { $("copy").textContent = "请手动复制所选密钥"; }
};
function clearSecret() {
  $("secret").value = "";
  $("copy").textContent = "复制密钥";
}
$("close").onclick = () => { clearSecret(); $("created").close(); };
$("created").onclose = clearSecret;
window.addEventListener("pagehide", clearSecret);
$("logout").onclick = async () => {
  try { await api("/logout", "POST"); document.body.replaceChildren(element("main","已退出 Studia 管理页。")); }
  catch (e) { $("error").textContent = e.message; }
};
async function init() {
  $("endpoint").textContent = location.origin + "/mcp";
  try {
    const session = await api("/session");
    csrf = session.token;
    $("account").textContent = session.name;
    for (const s of session.subjects) { subjects.set(s.id,s.name); check("subjects","subject",s.id,s.name); }
    for (const [p,title] of Object.entries(scopes)) check("permissions","permission",p,title);
    $("new").disabled = false;
    await load(1);
  } catch (e) { $("keys").textContent = e.message; }
}
init();

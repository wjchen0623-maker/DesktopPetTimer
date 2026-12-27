'use strict';
const $ = selector => document.querySelector(selector);
const cacheKey = 'DesktopPetTimer:review:20261227';
const items = new Map(artworks.map(a => [a.id,a]));
const names = {K:'刻晴',R:'时雨绮罗'};
let saved = [];
try { saved = JSON.parse(localStorage.getItem(cacheKey) || '[]'); } catch {}
const picks = new Set(Array.isArray(saved) ? saved.filter(id => items.has(id)) : []);
const modes = new Map([['0R','detail']]);
let stage = 0, current = '', visible = [], notice;
function refresh() {
  const n = picks.size;
  $('#summary').innerHTML = '<b>已选 ' + n + ' 张</b>' + [...picks].join('  ') +
    '<small>选择仅保存在本机。未选的现有姿势不会自动删除。</small>';
  $('#selected').textContent = '只看已选 · ' + n;
  for (const id of ['#copy','#reset','#export']) $(id).disabled = !n;
  for (const button of document.querySelectorAll('.pick')) {
    const on = picks.has(button.dataset.id);
    button.setAttribute('aria-pressed',String(on));
    button.textContent = on ? '✓ 已选' : '＋ 选入';
    button.closest('article').classList.toggle('picked',on);
  }
  $('#mark').textContent = picks.has(current) ? '✓ 取消选中' : '＋ 选入';
}
function save() {
  refresh();
  try { localStorage.setItem(cacheKey,JSON.stringify([...picks])); }
  catch { $('#summary small').textContent = '浏览器未允许记忆选项，请先复制编号。'; }
}
function toggle(id) {
  if (picks.has(id)) picks.delete(id); else picks.add(id);
  if (stage === 4) render();
  save();
}
function openPhoto(id) {
  current = id;
  const item = items.get(id);
  $('#heading').textContent = names[id[0]]+'  /  '+id+'　'+item.title;
  $('#big').src = $('#source').href = item.src;
  $('#big').alt = item.title;
  if (!$('#zoom').open) $('#zoom').showModal();
  refresh();
}
function move(step) {
  if (!visible.length) return $('#zoom').close();
  const i = visible.indexOf(current);
  openPhoto(visible[(i+step+visible.length)%visible.length]);
}
function render() {
  visible = [];
  const root = $('#library');
  root.replaceChildren();
  for(const button of document.querySelectorAll('[data-stage]')) button.setAttribute('aria-pressed',String(+button.dataset.stage===stage));
  if(stage===3) root.innerHTML='<p class="note">含早期站姿、Q 版和画风练习。草图与多视图仅供参考，未适配运行表盘。</p>';
  for(const who of ['K','R']) {
    if ($('#role').value && $('#role').value !== who) continue;
    const list = artworks.filter(a=>a.id[0]===who && (stage===4 ? picks.has(a.id) : stage===1 ? a.tag==='已收录' : a.stage===stage));
    if(!list.length) continue;
    const section = document.createElement('section');
    section.dataset.role = who;
    const subtitle = stage===0 ? (who==='K'?'即刻出发 · 站姿':'指尖比心 · 手势') : '';
    section.innerHTML='<div class="row"><h2>'+names[who]+'<span>'+subtitle+'　'+list.length+' 张</span></h2><div class="modes"></div></div><div class="grid"></div>';
    const grid = section.querySelector('.grid');
    const key=stage+who;
    const views = [['full','全身'],['face','面部']];
    if (who==='K'||list.every(a=>a.stage===0)) views.push(['detail',who==='K'?'膝盖与脚':'指尖']);
    const applyMode=mode=>{
      modes.set(key,mode);
      grid.className='grid '+mode;
      for (const b of section.querySelectorAll('.modes button')) b.setAttribute('aria-pressed',String(b.value===mode));
    };
    for(const [mode,title] of views) {
      const b=document.createElement('button');
      b.value=mode;b.textContent=title;b.onclick=()=>applyMode(mode);
      section.querySelector('.modes').append(b);
    }
    applyMode(views.some(([m])=>m===modes.get(key))?modes.get(key):'full');
    grid.style.setProperty('--cols',Math.min(5,Math.max(3,list.length)));
    for(const a of list) {
      visible.push(a.id);
      const card = document.createElement('article');
      card.innerHTML='<button class="art '+(who==='K'?'legs':'finger')+'" aria-label="放大 '+a.id+'"><img loading="lazy" decoding="async" alt="'+a.title+'" src="'+a.src+'"></button>'+
      '<div class="meta"><div><strong>'+a.id+'</strong> <b>'+a.title+'</b></div><span>'+(a.tag==='已收录'?'上轮收录':a.tag)+'</span></div>'+
      '<button class="pick" data-id="'+a.id+'" aria-label="选择 '+a.id+'"></button>';
      card.querySelector('.art').onclick=()=>openPhoto(a.id);
      card.querySelector('.pick').onclick=()=>toggle(a.id);
      grid.append(card);
    }
    root.append(section);
  }
  if(!visible.length) root.innerHTML='<p id="empty">这组暂无已选图片。切换角色或返回其他分组继续挑选。</p>';
  refresh();
}
for(const b of document.querySelectorAll('[data-stage]')) b.onclick=()=>{
  stage=Number(b.dataset.stage);if(stage===4)$('#role').value='';render();window.scrollTo(0,0);
};
$('#role').onchange=()=>{render();window.scrollTo(0,0)};
$('#background').onclick=e=>{e.target.textContent=document.body.classList.toggle('light')?'切换深底':'切换浅底'};
$('#close').onclick=()=>$('#zoom').close();
$('#mark').onclick=()=>{
  const oldIndex = visible.indexOf(current);
  toggle(current);
  if(stage===4&&!visible.includes(current)) {
    if(visible.length) openPhoto(visible[oldIndex%visible.length]);else $('#zoom').close();
  }
};
$('#prev').onclick=()=>move(-1);$('#next').onclick=()=>move(1);
$('#zoom').onkeydown=e=>{if(e.key==='ArrowLeft'||e.key==='ArrowRight'){e.preventDefault();move(e.key==='ArrowLeft'?-1:1)}};
$('#reset').onclick=()=>{if(confirm('清空当前选中的编号？')){picks.clear();render();save()}};
function selection() {return '我选的立绘编号是 '+[...picks].join('、');}
$('#copy').onclick=async()=>{
  try {
    await navigator.clipboard.writeText(selection());
    $('#copy').textContent='已复制，粘贴到对话';
    clearTimeout(notice);notice=setTimeout(()=>$('#copy').textContent='复制编号',2600);
  } catch {
    $('#codes').value=selection();$('#copybox').showModal();$('#codes').select();
  }
};
$('#export').onclick=()=>{
  const text=selection()+'\n\n'+[...picks].map(id=>[id,names[id[0]],items.get(id).title,items.get(id).tag].join('  ')).join('\n');
  const a=document.createElement('a');
  a.href=URL.createObjectURL(new Blob(['\uFEFF',text],{type:'text/plain;charset=utf-8'}));
  a.download='桌宠立绘选图.txt';a.click();setTimeout(()=>URL.revokeObjectURL(a.href),2500);
};
render();

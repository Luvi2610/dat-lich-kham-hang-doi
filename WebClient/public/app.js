'use strict';
const $ = id => document.getElementById(id);
const text = (id, value) => $(id).textContent = value;
const show = (id, yes = true) => $(id).hidden = !yes;
const pad = n => String(n).padStart(2,'0');
const num = n => n == null ? '—' : String(n).padStart(3,'0');
const today = new Intl.DateTimeFormat('sv-SE',{timeZone:'Asia/Ho_Chi_Minh'}).format(new Date());
const dayAt = n => new Date(Date.parse(today) + 86400000*n).toISOString().slice(0,10);
const short = date => date.split('-').reverse().join('/');
const uuid = /^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i;
const titles = {
  book: ['Đặt lịch khám','Chọn bác sĩ và thời gian khám phù hợp.'],
  lookup: ['Phiếu hẹn','Tra cứu thông tin và theo dõi lượt khám của bạn.'],
  staff: ['Điều hành hàng đợi','Chọn phòng và ngày khám để gọi bệnh nhân theo số thứ tự.']
};
let doctors = [], doctor, date = today, time = '', page, ticket, queue, week = 0;
let lastId = sessionStorage.getItem('appointment') || '';
let revision = 0, lookupRev = 0, timer, saving = false;
let hub, watched, connecting = false;

function node(tag, label, cls) {
  const el = document.createElement(tag);
  el.textContent = label;
  if (cls) el.className = cls;
  return el;
}
function notify(message) {
  clearTimeout(timer);
  text('toast',message);
  show('toast');
  timer = setTimeout(() => show('toast',false),3700);
}
function error(message) {
  text('error',message);
  show('error',!!message);
}
async function api(url, method = 'GET', body, staff = false) {
  const headers = {};
  if (body) headers['Content-Type'] = 'application/json';
  if (staff) headers['X-Staff-Key'] = $('key').value.trim();
  const res = await fetch(url,{method,headers,body:body && JSON.stringify(body),signal:AbortSignal.timeout(12000)});
  if (res.status === 204) return;
  const data = await res.json().catch(() => null);
  if (!res.ok) throw new Error(data?.message || 'Chưa kết nối được dịch vụ. Vui lòng thử lại.');
  return data;
}
function action(fn) {
  return async event => {
    event.preventDefault();
    error('');
    try { await fn(event); }
    catch (e) { notify(e.message); }
  };
}

function renderDoctor() {
  text('doctor','BS. ' + doctor.name);
  text('specialty',doctor.specialty);
  text('avatar',doctor.name.split(' ').slice(-2).map(v => v[0]).join(''));
  text('room','Phòng ' + doctor.room);
}
function renderOptions() {
  const clean = value => value.toLowerCase().normalize('NFD').replace(/\p{M}/gu,'').replaceAll('đ','d');
  const q = clean($('search').value.trim());
  const options = $('options');
  options.replaceChildren();
  for (const d of doctors.filter(d => clean(d.name+' '+d.specialty+' '+d.room).includes(q))) {
    const button = node('button','BS. '+d.name);
    button.append(node('small',d.specialty+' · Phòng '+d.room));
    button.onclick = () => {
      doctor = d;
      toggle(false);
      renderDoctor();
      selectDay(date);
    };
    options.append(button);
  }
  if (!options.childElementCount) options.append(node('p','Không tìm thấy bác sĩ.'));
}
function toggle(open) {
  show('menu',open);
  $('picker').setAttribute('aria-expanded',String(open));
  if (open) {
    $('search').value = '';
    renderOptions();
    $('search').focus();
  }
}
$('picker').onclick = () => toggle($('menu').hidden);
$('search').oninput = renderOptions;
document.addEventListener('click',e => { if (!e.target.closest('.pick')) toggle(false); });
document.addEventListener('keydown',e => { if (e.key === 'Escape') toggle(false); });

function renderDays() {
  const days = $('days');
  days.replaceChildren();
  for (let i=week*7; i<week*7+7; i++) {
    const iso = dayAt(i);
    const dow = new Date(iso).getUTCDay();
    const btn = node('button',i===0 && innerWidth>490 ? 'Hôm nay' : dow===0 ? 'CN' : 'Th '+(dow+1));
    btn.append(node('b',iso.slice(-2)));
    btn.title = short(iso);
    btn.setAttribute('aria-pressed',String(iso===date));
    btn.classList.toggle('selected',iso===date);
    btn.onclick = () => selectDay(iso);
    days.append(btn);
  }
  $('prev').disabled = week===0;
  $('nextWeek').disabled = week===1;
  const from = dayAt(week*7).slice(5,7), to = dayAt(week*7+6).slice(5,7);
  text('month','Tháng ' + (from===to ? from : from+' – '+to));
}
function selectDay(iso) {
  date = iso;
  time = '';
  queue = null;
  $('slots').replaceChildren();
  $('call').disabled = $('finish').disabled = true;
  renderDays();
  summary();
  refresh();
}
$('prev').onclick = () => { week = 0; selectDay(today); };
$('nextWeek').onclick = () => { week = 1; selectDay(dayAt(7)); };

function summary() {
  text('summary',time ? time+'  ·  '+short(date)+'  ·  P. '+doctor.room : 'Chưa chọn giờ khám');
  $('submit').disabled = !time || saving;
}
function renderSlots(slots) {
  const root = $('slots');
  if (time && !slots.some(s => s.time===time && s.remaining>0)) {
    time = '';
    notify('Khung giờ vừa chọn không còn trống.');
  }
  root.replaceChildren();
  if (!slots.length) root.append(node('p','Hôm nay đã hết giờ khám. Vui lòng chọn ngày khác.'));
  for (const [label,begin,end] of [['Buổi sáng',0,12],['Buổi chiều',12,18],['Buổi tối',18,24]]) {
    const group = slots.filter(s => +s.time.slice(0,2)>=begin && +s.time.slice(0,2)<end);
    if (!group.length) continue;
    const box = node('div','','times');
    root.append(node('div',label,'period'),box);
    for (const s of group) {
      const btn = node('button',s.time);
      btn.append(node('small',s.remaining ? 'Còn '+s.remaining+' chỗ' : 'Hết chỗ'));
      btn.disabled = !s.remaining;
      btn.classList.toggle('selected',s.time===time);
      btn.setAttribute('aria-pressed',String(s.time===time));
      btn.onclick = () => { time = s.time; renderSlots(slots); };
      box.append(btn);
    }
  }
  summary();
}
function renderQueue(q) {
  queue = q;
  text('queueRoom','Phòng '+doctor.room);
  text('queueFor','BS. '+doctor.name+' · '+short(date));
  text('serving',num(q.serving));
  text('waiting',pad(q.waiting.length));
  text('line',q.waiting.length ? 'Tiếp theo   ·   '+q.waiting.slice(0,4).map(num).join('   ›   ') :
    q.pending ? 'Đang cấp số cho '+q.pending+' lịch hẹn' : 'Chưa có người chờ khám');
  text('progress',q.completed+' lượt đã hoàn tất  ·  '+q.pending+' lượt đang cấp số');
  $('tickets').replaceChildren(...q.waiting.map(n => node('span',num(n))));
  const future = date>today;
  text('policy',future ? q.allowFuture ? 'Chế độ minh họa cho ngày '+short(date)+'.' :
    'Chỉ được gọi số trong ngày hôm nay.' : 'Hãy hoàn tất lượt đang khám trước khi gọi số kế tiếp.');
  $('call').disabled = (future && !q.allowFuture) || !!q.serving || !q.waiting.length;
  $('finish').disabled = (future && !q.allowFuture) || !q.serving;
}
function renderReceipt(a) {
  const status = {
    Pending:['Đang cấp số','Lịch đã được ghi nhận. Phiếu sẽ tự cập nhật khi có số.'],
    Waiting:['Đang chờ',a.ahead ? 'Còn '+a.ahead+' người chờ trước bạn.' : 'Bạn là người tiếp theo trong hàng đợi.'],
    Serving:['Đang khám','Đã đến lượt bạn. Vui lòng vào phòng '+a.room+'.'],
    Completed:['Hoàn tất','Lượt khám đã hoàn tất.'],
    Cancelled:['Đã hủy','Lịch hẹn đã được hủy.']
  };
  ticket = a;
  show('findHint',false);
  show('receipt');
  text('badge',status[a.status][0]);
  text('guidance',status[a.status][1]);
  text('ticketNo',num(a.ticket));
  const detail = $('detail');
  detail.replaceChildren();
  for (const [label,value] of [['Bệnh nhân',a.patientName],['Bác sĩ','BS. '+a.doctorName],
    ['Chuyên khoa',a.specialty],['Phòng',a.room],['Lịch khám',a.time+' · '+short(a.date)],['Mã hẹn',a.id]]) {
    detail.append(node('dt',label),node('dd',value));
  }
  show('cancel',['Pending','Waiting'].includes(a.status));
}
async function find(id) {
  if (!uuid.test(id)) throw new Error('Vui lòng nhập đầy đủ mã lịch hẹn.');
  const current = ++lookupRev;
  const a = await api('/appointments/'+id);
  if (page!=='lookup' || current!==lookupRev) return;
  lastId = id;
  sessionStorage.setItem('appointment',id);
  $('code').value = id;
  date = a.date;
  doctor = doctors.find(d => d.id===a.doctorId);
  renderReceipt(a);
  show('board');
  show('stats');
  await refresh();
}
$('find').onsubmit = action(async () => {
  ++revision;
  ++lookupRev;
  ticket = null;
  for (const id of ['receipt','board','stats']) show(id,false);
  show('findHint');
  await find($('code').value.trim());
});
$('book').onsubmit = action(async () => {
  if (!time || saving) return;
  saving = true;
  summary();
  try {
    const a = await api('/appointments','POST',{
      ...Object.fromEntries(new FormData($('book'))),doctorId:doctor.id,date,time
    });
    $('book').reset();
    lastId = a.id;
    sessionStorage.setItem('appointment',a.id);
    time = '';
    location.hash = 'lookup';
    notify('Đã đặt lịch. Hãy lưu mã hẹn của bạn.');
  } finally { saving = false; summary(); refresh(); }
});
$('copy').onclick = action(async () => {
  await navigator.clipboard.writeText(ticket.id);
  notify('Đã sao chép mã hẹn.');
});
$('cancel').onclick = () => {
  text('cancelText','Bạn sẽ hủy lịch lúc '+ticket.time+' ngày '+short(ticket.date)+' với BS. '+ticket.doctorName+'.');
  $('confirm').returnValue = 'keep';
  $('confirm').showModal();
};
$('confirm').onclose = action(async () => {
  if ($('confirm').returnValue!=='cancel') return;
  await api('/appointments/'+ticket.id,'DELETE');
  notify('Đã hủy lịch khám.');
  await refresh();
});
async function serve(complete) {
  if (!$('key').value) throw new Error('Hãy nhập mã nhân viên.');
  const path = complete ? 'complete?ticket='+queue.serving+'&' : 'next?';
  $('call').disabled = $('finish').disabled = true;
  try {
    const result = await api('/queues/'+doctor.id+'/'+path+'date='+date,'POST',null,true);
    notify((complete ? 'Đã hoàn tất số ' : 'Đang mời số ')+num(result.ticket));
  } finally { await refresh(); }
}
$('call').onclick = action(() => serve(false));
$('finish').onclick = action(() => serve(true));

// Sự kiện chỉ báo có thay đổi. REST luôn cung cấp trạng thái mới nhất sau khi kết nối lại.
async function refresh() {
  if (!doctor || (page==='lookup' && !ticket)) return;
  const seq = ++revision;
  const id = doctor.id, day = date;
  const group = id+'/'+day;
  if (hub?.state==='Connected' && watched!==group) {
    watched = group;
    try { await hub.invoke('Watch',id,day); }
    catch { watched = ''; }
  }
  if (seq!==revision) return;
  try {
    const [q,s,a] = await Promise.all([
      api('/queues/'+id+'?date='+day),
      page==='book' && api('/doctors/'+id+'/slots?date='+day),
      page==='lookup' && api('/appointments/'+ticket.id)
    ]);
    if (seq!==revision) return;
    renderQueue(q);
    if (s) renderSlots(s.slots);
    if (a) renderReceipt(a);
    error('');
  } catch (e) {
    if (seq===revision) error(e.message);
  }
}
function connection(ok) {
  text('connection',ok ? 'Trực tuyến' : 'Đang kết nối lại');
  $('connection').classList.toggle('online',ok);
  watched = '';
  if (ok) refresh();
}
async function connect() {
  if (connecting || !hub || hub.state!=='Disconnected') return;
  connecting = true;
  try { await hub.start(); connection(true); }
  catch { connection(false); }
  finally { connecting = false; }
}
function live() {
  if (!window.signalR) { connection(false); return; }
  hub = new signalR.HubConnectionBuilder().withUrl('/hubs/queue').withAutomaticReconnect().build();
  hub.on('QueueChanged',evt => {
    if (evt.doctorId===doctor?.id && evt.date===date) refresh();
  });
  hub.onreconnecting(() => connection(false));
  hub.onreconnected(() => connection(true));
  hub.onclose(() => connection(false));
  connect();
}
async function route() {
  ++revision;
  ++lookupRev;
  page = Object.hasOwn(titles,location.hash.slice(1)) ? location.hash.slice(1) : 'book';
  document.querySelectorAll('nav a').forEach(a => a.classList.toggle('active',a.hash==='#'+page));
  text('title',titles[page][0]);
  text('subtitle',titles[page][1]);
  document.title = titles[page][0]+' • An Tâm';
  for (const id of ['choose','board']) show(id,page!=='lookup');
  for (const id of ['patient','timeBlock']) show(id,page==='book');
  for (const id of ['controls','stats']) show(id,page==='staff');
  show('lookup',page==='lookup');
  show('receipt',false);
  show('findHint');
  error('');
  toggle(false);
  ticket = null;
  window.scrollTo(0,0);
  if (page==='lookup') {
    $('code').value = lastId;
    if (lastId) try { await find(lastId); } catch (e) { error(e.message); }
    return;
  }
  if (date<today || date>dayAt(13)) date = today;
  week = date>=dayAt(7) ? 1 : 0;
  renderDoctor();
  selectDay(date);
}
async function init() {
  text('today','Hôm nay, '+short(today));
  try {
    doctors = await api('/doctors');
    if (!doctors.length) throw new Error();
  } catch {
    error('Chưa tải được danh sách bác sĩ. Đang thử lại…');
    setTimeout(init,3500);
    return;
  }
  doctor = doctors[0];
  window.onhashchange = route;
  window.addEventListener('resize',renderDays);
  await route();
  live();
  setInterval(connect,5000);
  setInterval(refresh,15000);
  document.addEventListener('visibilitychange',() => { if (!document.hidden) refresh(); });
}
init();

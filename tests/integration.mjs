// Node.js 22+. Chỉ chạy trên bộ dữ liệu dành cho kiểm thử.
import assert from 'node:assert/strict';
import { setTimeout as delay } from 'node:timers/promises';
import { randomInt } from 'node:crypto';

const base = process.env.TEST_URL || 'http://127.0.0.1:18099';
const key = process.env.STAFF_KEY || 'phongkham09';
export async function request(path, method='GET', body, staffKey) {
  const headers = {'Content-Type':'application/json'};
  if (staffKey) headers['X-Staff-Key'] = staffKey;
  const res = await fetch(base+path,{method,headers,body:body && JSON.stringify(body),signal:AbortSignal.timeout(8000)});
  const data = await res.json().catch(()=>null);
  return {status:res.status,data};
}
export async function check(expected,...args) {
  const res = await request(...args);
  assert.equal(res.status,expected,args[0]+' '+JSON.stringify(res));
  return res.data;
}
export async function waitUntil(read, test, timeout=15000) {
  const limit = Date.now()+timeout;
  let value;
  do {
    value = await read();
    if (test(value)) return value;
    await delay(160);
  } while (Date.now()<limit);
  throw Error('Quá thời gian chờ: '+JSON.stringify(value));
}
export async function testDay(offset) {
  const current = (await check(200,'/doctors/1/slots')).date;
  return new Date(Date.parse(current)+offset*86400000).toISOString().slice(0,10);
}
export function patient(doctorId, date, time='08:00') {
  return {doctorId,date,time,patientName:'Khách thử',phone:'09'+String(randomInt(1e8)).padStart(8,'0')};
}
export const read = id => check(200,'/appointments/'+id);
export const issued = id => waitUntil(()=>read(id),a=>a.status==='Waiting',45000);

// Kiểm tra SignalR qua WebSocket thật, không cần gói npm hoặc truy vấn định kỳ.
async function watch(doctorId,date) {
  const ws = new WebSocket(base.replace(/^http/,'ws')+'/hubs/queue');
  const events = [];
  const send = x=>ws.send(JSON.stringify(x)+'\x1e');
  await new Promise((resolve,reject)=>{
    const timer = setTimeout(()=>reject(Error('SignalR timeout')),8000);
    ws.onerror = reject;
    ws.onopen = ()=>send({protocol:'json',version:1});
    ws.onmessage = e=>{
      for (const frame of e.data.split('\x1e').filter(Boolean)){
        const msg = JSON.parse(frame);
        if (!msg.type) send({type:1,invocationId:'1',target:'Watch',arguments:[doctorId,date]});
        if (msg.type===3) {
          clearTimeout(timer);
          if (msg.error) reject(Error(msg.error)); else resolve();
        }
        if (msg.target==='QueueChanged') events.push(msg.arguments[0]);
        if (msg.type===6) send({type:6});
      }
    };
  });
  return {ws,events};
}

async function run() {
  const date = await testDay(12);
  const [doc] = await check(200,'/doctors?q=203');
  assert.equal(doc.id,5);
  const slots = '/doctors/5/slots?date='+date;
  const {capacity} = doc;
  const time = (await check(200,slots)).slots.find(s=>s.remaining===capacity && s.time!=='09:00')?.time;
  assert.ok(time,'Không còn khung giờ trống trong bộ dữ liệu thử.');
  const free = async ()=>(await check(200,slots)).slots.find(s=>s.time===time).remaining;
  assert.equal(await free(),capacity,'Cần phòng 203 trống trong ngày thử.');
  await check(404,'/doctors/999/slots');
  await check(400,'/doctors/1/slots?date=2020-01-01');
  await check(400,'/appointments','POST',patient(5,date,'11:45'));
  await check(400,'/appointments','POST',{...patient(5,date),phone:'123'});
  console.log('PASS Tra cứu, ngày ngoài phạm vi, sai khung giờ và sai số điện thoại');
  const q = '/queues/5', query = '?date='+date;
  const a = await watch(5,date), b = await watch(6,date);
  try {
    const payloads = Array.from({length:12},()=>patient(5,date,time));
    const results = await Promise.all(payloads.map(p=>request('/appointments','POST',p)));
    const bookings = results.filter(r=>r.status===202);
    assert.equal(bookings.length,capacity);
    assert.equal(results.filter(r=>r.status===409).length,12-capacity);
    assert.equal(await free(),0);
    const people = (await Promise.all(bookings.map(r=>issued(r.data.id)))).sort((x,y)=>x.ticket-y.ticket);
    assert.equal(new Set(people.map(p=>p.ticket)).size,capacity);
    assert.equal(people[2].ahead,2);
    const first = payloads[results.findIndex(r=>r.status===202)];
    await check(409,'/appointments','POST',{...first,time:'09:00'});
    console.log('PASS 12 yêu cầu đồng thời, '+capacity+' lịch hợp lệ, '+(12-capacity)+' xung đột, số duy nhất, chặn trùng điện thoại');
    await check(204,'/appointments/'+people[1].id,'DELETE');
    await check(204,'/appointments/'+people[1].id,'DELETE');
    assert.equal(await free(),1);
    assert.equal((await read(people[2].id)).ahead,1);
    await check(401,q+'/next'+query,'POST',null,'sai');
    const calls = await Promise.all([1,2].map(()=>request(q+'/next'+query,'POST',null,key)));
    assert.deepEqual(calls.map(r=>r.status).sort(),[200,409]);
    assert.equal((await check(200,q+query)).serving,people[0].ticket);
    await check(409,'/appointments/'+people[0].id,'DELETE');
    await check(409,q+'/complete'+query+'&ticket='+people[2].ticket,'POST',null,key);
    await check(200,q+'/complete'+query+'&ticket='+people[0].ticket,'POST',null,key);
    const next = await check(200,q+'/next'+query,'POST',null,key);
    assert.equal(next.ticket,people[2].ticket);
    await check(200,q+'/complete'+query+'&ticket='+next.ticket,'POST',null,key);
    await check(409,q+'/next'+query,'POST',null,key);
    assert.equal((await read(people[2].id)).status,'Completed');
    console.log('PASS Hủy trả chỗ, xác thực, gọi đồng thời, bỏ số hủy, hoàn tất và hàng đợi rỗng');
    const events = await waitUntil(()=>a.events,ev=>ev.filter(x=>x.action==='Completed').length>=2);
    for(const action of ['Booked','Issued','Cancelled','Serving','Completed'])
      assert.ok(events.some(x=>x.action===action),action);
    assert.ok(events.every(x=>x.doctorId===5 && x.date===date && !x.patientName && !x.phone && !x.appointmentId));
    assert.equal(b.events.length,0);
    console.log('PASS SignalR đúng nhóm nhận '+events.length+' sự kiện, nhóm khác nhận 0');
  } finally {a.ws.close();b.ws.close();}
}
if (process.argv[1]?.endsWith('integration.mjs')) await run();

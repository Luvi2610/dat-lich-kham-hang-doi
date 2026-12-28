// Tên dự án và cổng cố định để không dừng bộ dịch vụ đang trình diễn.
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { check, testDay, patient, read, issued } from './integration.mjs';

if (process.env.TEST_URL && process.env.TEST_URL!=='http://127.0.0.1:18099') throw Error('Cổng thử phải là 18099.');
const cmd = (...args)=>execFileSync('docker',['compose','-p','datlichkham09test',...args],{encoding:'utf8'});
assert.match(cmd('port','web','80'),/127\.0\.0\.1:18099/);
const date = await testDay(11);
const book = async time => (await check(202,'/appointments','POST',patient(6,date,time))).id;
let id, cancelled;
try {
  cmd('stop','worker');
  cancelled = await book('09:30');
  id = await book('09:30');
  assert.equal((await read(id)).status,'Pending');
  await check(204,'/appointments/'+cancelled,'DELETE');
} finally {cmd('start','worker');}
const ticket = (await issued(id)).ticket;
assert.equal((await read(cancelled)).status,'Cancelled');
assert.equal((await read(cancelled)).ticket,null);
console.log('PASS Worker khởi động lại, cấp số '+ticket+' và bỏ qua lịch đã hủy khi Pending');
let other;
try {
  cmd('stop','rabbitmq');
  other = await book('10:00');
  assert.equal((await read(other)).status,'Pending');
} finally {cmd('start','rabbitmq');}
assert.equal((await issued(other)).ticket,ticket+1);
console.log('PASS RabbitMQ khởi động lại, outbox phát lại lệnh và cấp số '+(ticket+1));
for (const code of [id,other]) await check(204,'/appointments/'+code,'DELETE');

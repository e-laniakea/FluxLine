// Windows test vector -> actual Worker/SQLite on loopback -> production Android
// transport and crypto on the JVM. No Cloudflare account or deployment required.
import assert from 'node:assert/strict';
import { createHash, randomBytes } from 'node:crypto';
import { execFile } from 'node:child_process';
import { promisify } from 'node:util';
import { createRequire } from 'node:module';
import { join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { readFileSync, mkdirSync } from 'node:fs';

const run=promisify(execFile);
const root=fileURLToPath(new URL('../../', import.meta.url));
const worker=join(root,'cloud');
const config=JSON.parse(readFileSync(join(worker,'wrangler.jsonc'),'utf8'));
const vectors=join(root,'dist','checks');
const sample=name=>readFileSync(join(vectors,'sample.'+name),'utf8').trim();
const reader=createHash('sha256').update('laniakea-v1:read:'+sample('seed')).digest('base64url');
const writer=randomBytes(32).toString('base64url');
const snapshot=sample('blob');
const hash=s=>createHash('sha256').update(s).digest('hex');

const classes=join(root,'android','build','loopback');
mkdirSync(classes,{recursive:true});
const bin=process.env.JAVA_HOME?resolve(process.env.JAVA_HOME,'bin'):'';
const exec=name=>bin?join(bin,name):name;
const src=join(root,'android','src','com','laniakea','dashboard');
await run(exec('javac'),['-encoding','UTF-8','-d',classes,join(src,'Dashboard.java'),
    join(src,'Cloud.java'),join(root,'android','tests','CloudLoopback.java')]);

const {Miniflare, convertV4MiniflareOptions}=createRequire(import.meta.url)('miniflare');
const options={
    host:'127.0.0.1',port:0,modulesRoot:worker,cf:false,
    compatibilityDate:config.compatibility_date,
    modules:[
        {type:'ESModule',path:join(worker,config.main)},
        {type:'ESModule',path:join(worker,'protocol.mjs')},
        {type:'Text',path:join(worker,'viewer.html'),contents:'<!doctype html><title>Test</title>'}
    ],
    bindings:{READ_HASH:hash(reader),WRITE_HASH:hash(writer)},
    durableObjects:{QUOTA:{className:'QuotaBoard',useSQLite:true}},
    durableObjectsPersist:false
};
const mf=new Miniflare(convertV4MiniflareOptions?convertV4MiniflareOptions(options):options);
try{
    const local=await mf.ready;
    assert.equal(local.hostname,'127.0.0.1');
    async function android(phase){
        const {stdout}=await run(exec('java'),['-cp',classes,'com.laniakea.dashboard.CloudLoopback',
            vectors,local.port,phase],{timeout:25000});
        process.stdout.write(stdout);
    }
    async function desktop(data){
        const resp=await mf.dispatchFetch('https://unit.example/v1/sync',{
            method:'POST',body:JSON.stringify(data),
            headers:{Authorization:'Bearer '+writer,'Content-Type':'application/json'}});
        assert.equal(resp.status,200);
        return await resp.json();
    }
    await android('empty');
    const first=await desktop({busy:false,blob:snapshot});
    await android('online');
    const job=await desktop({busy:true});
    assert(job.requested>job.done);
    await android('busy');
    const finished=await desktop({busy:false,blob:snapshot,done:job.requested,result:'ok'});
    assert(finished.updatedAt>first.updatedAt);
    await android('done');
    await desktop({busy:false,offline:true});
    await android('offline');
}finally{await mf.dispose();}

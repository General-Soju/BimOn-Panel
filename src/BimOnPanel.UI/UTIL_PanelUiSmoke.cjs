// ============================================================
// [파일 역할] WebView 브리지 없이 AI 선택/이어가기 DOM 동작 검증
// [핵심 로직] 실제 UI HTML 실행 후 제공자 전환·대화 복사·기록 분리 검사
// [연결 문서] docs/USAGE.md #AI와-모델-선택
// [최종 동기화] 2026-12-01
// ============================================================
const fs = require('node:fs');
const path = require('node:path');
const assert = require('node:assert/strict');
const { JSDOM } = require(path.resolve(__dirname, '../../artifacts/ui-test-runtime/node_modules/jsdom'));
const sent = []; let receive;
const dom = new JSDOM(fs.readFileSync(path.join(__dirname, 'UI_panel.html'), 'utf8'), {
  runScripts: 'dangerously', url: 'https://bimon.local/', beforeParse(w) {
    w.chrome = { webview: { postMessage: m => sent.push(m), addEventListener: (_, fn) => { receive = fn; } } };
    w.HTMLDialogElement.prototype.showModal = function() { this.open = true; };
    w.HTMLDialogElement.prototype.close = function() { this.open = false; };
  }
});
const d=dom.window.document, emit=m=>receive({data:m}), el=id=>d.getElementById(id);
emit({type:'aiConfig',provider:'claude',model:'sonnet',capability:'MCP'});
emit({type:'modelCatalog',provider:'claude',models:[{id:'sonnet',name:'Sonnet'},{id:'opus',name:'Opus'}]});
assert.equal(el('modelSelect').value,'sonnet');
assert.match(el('modelBadge').textContent,/sonnet/);
el('providerSelect').value='gpt'; el('providerSelect').dispatchEvent(new dom.window.Event('change'));
assert.equal(sent.at(-1).type,'loadModels'); assert.equal(sent.at(-1).provider,'gpt');
emit({type:'modelCatalog',provider:'gpt',models:[{id:'real-model',name:'Real model',isDefault:true}]});
el('applyAiBtn').click(); assert.equal(sent.at(-1).type,'applyAI'); assert.equal(sent.at(-1).model,'real-model');
emit({type:'aiConfig',provider:'gpt',model:'real-model',capability:'대화 (MCP 실행 미지원)'});
emit({type:'aiSelectionFinished'}); assert(el('captureBtn').disabled);
emit({type:'turnCompleted',resultText:'account reply'});
el('handoffBtn').click(); assert(el('continueDialog').open); assert(!sent.some(x=>x.type==='handOff'));
el('copyChatBtn').click(); assert.equal(sent.at(-1).type,'copyConversation'); assert.match(sent.at(-1).text,/account reply/);
emit({type:'contextTransfer',continued:true,snapshotReused:true,sentCharacters:200,baselineCharacters:2000}); assert.match(el('chat').textContent,/토큰 사용량 아님/);
emit({type:'threadCleared'}); assert(!el('chat').textContent.includes('account reply'));
emit({type:'modelCatalog',provider:'gpt',error:'login required'}); assert(el('applyAiBtn').disabled);
console.log('PASS UI: initial model, provider catalog, apply, capabilities, continue dialog, copy, separated history, failed catalog');
dom.window.close();

const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');

module.exports = function loadScanner(htmlPath = path.join(__dirname, '../minecraft-mod-malware-checker.html')) {
  const html = fs.readFileSync(htmlPath, 'utf8');
  const src = html.slice(html.indexOf('<script>', html.indexOf('</script>')) + 8, html.lastIndexOf('</script>'));
  const dummy = { addEventListener() {}, querySelectorAll() { return []; }, querySelector() { return this; },
    classList: { add() {}, remove() {}, toggle() {} }, setAttribute() {}, style: {}, dataset: {} };
  dummy.parentElement = dummy;
  Object.assign(dummy, { Blob, Response, DecompressionStream, TextDecoder, atob });
  const dom = { ...dummy, documentElement: dummy, body: dummy };
  const scope = { URL, URLSearchParams, AbortController, console, document: dom, window: dummy, atob, btoa, TextDecoder, TextEncoder, Blob, Response,
    DecompressionStream, crypto, performance, setTimeout, clearTimeout, requestAnimationFrame: setImmediate };
  return vm.runInNewContext(src+'\n;({reportWithDetails,encodeReportSample,stolenInventory,theftMechanics,compiledToastVulnerability,isLegacyToastFormat,verifiedWindowsDllSearchWrapper,plainPhoneticTableStrings,mcCosmeticRoute,reflectionSymbolHit,javaRemoteLoadTier,jvmDiagnosticOnly,jvmUrlMetadataCopy,compiledDisabledHttpOutput,srcFileLeak:HEUR.find(h=>h.id==="h-srcfile-leak").fn,mcAccountSavePath,mcHeaderEvidence,mcSessionRule:HEUR.find(h=>h.id==="cred-mc-session").fn,payloadByteProof,analyze,mergeDownloaded,finalizeScan:typeof finalizeScan==="function"?finalizeScan:null, score, localClassBytesProof, diagnosticGuardProof, remoteOperandProof, parseClassFull, insOf, compiledShellProof, urlRisk, classifyShellArgv, archiveModelNumeric, archiveBudget, gzipNbtOutputLimit, extendNbtStrings, archiveErrorReason, decodeCompressedForScan, readEntry, parseZip, RULES, buildSubmissionReport, normalizeReportEndpoint, sendSubmissionRequest, runRules, computeFileTiers, fileTier, activeCode, HEUR, collectDownloadUrls:typeof collectDownloadUrls==="function"?collectDownloadUrls:null, decodedPayload:typeof decodedPayload==="function"?decodedPayload:null})', scope, {filename: htmlPath});
};

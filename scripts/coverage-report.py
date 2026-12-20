#!/usr/bin/env python3
import json,hashlib,pathlib
root=pathlib.Path(__file__).resolve().parent.parent
symbols=json.loads((root/'data/symbols.json').read_text())['entries']
reference=json.loads((root/'tests/reference-inventory.json').read_text())
counts={k:len(v.split(' ')) for k,v in reference['categories'].items()}
for cat,inventory in reference['categories'].items():assert set(inventory.split(' '))=={s['symbol'] for s in symbols if s['category']==cat}
corpus=json.loads((root/'tests/reference-corpus.json').read_text())['profiles']
report={'chartRevision':reference['revision'],'sourceSha256':hashlib.sha256((root/'data/sources/IPA_Kiel.pdf').read_bytes()).hexdigest(),'chartCategories':counts,'chartEntries':sum(counts.values()),'engineExtensions':sum(s['category']=='engine extension' for s in symbols),'readerTreatmentCounts':{reader:{kind:sum(s['reader'][reader]['status']==kind for s in symbols) for kind in ['approximate','articulation-only']} for reader in ['en','de']},'syntheticDemonstrationCount':sum(s['audioAvailable'] for s in symbols),'corpusByProfile':{k:len(v) for k,v in corpus.items()},'corpusReaderCases':2*sum(map(len,corpus.values())),'russianLetterCoverage':''.join(sorted(set(''.join(corpus['ru']).lower())&set('абвгдеёжзийклмнопрстуфхцчшщъыьэюя'))),'productionWholeWordCueLookups':'None; examples/exception packs are empty and are not loaded by the production pipeline. Lifecycle test removes both files physically.','linguisticReviewStatus':'Owner listening feedback: Bücher, Straße and sprechen were reported correct with robotic voice quality. No broader listening study or native-speaker validation. See the independent comparison report, including two engine discrepancies.'}
(root/'tests/evidence/coverage-report.json').write_text(json.dumps(report,ensure_ascii=False,indent=2)+'\n')
print(json.dumps(report,ensure_ascii=False,indent=2))

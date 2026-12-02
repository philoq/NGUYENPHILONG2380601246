// Local public-POI samples only. --collect-osrm queries a reference engine, never ground truth or traffic.
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
const root=path.resolve(path.dirname(fileURLToPath(import.meta.url)),'..');
const dir=path.join(root,'docs/evidence/kg4-calibration-20261110');
const profile=JSON.parse(fs.readFileSync(path.join(root,'travel_planner_api/Data/dalat-estimate-profile.json'),'utf8'));
const previous=JSON.parse(fs.readFileSync(path.join(dir,'profile-v3.json'),'utf8'));
const points={palace:[11.937626,108.440385],station:[11.9268818,108.4455138],tung:[11.9442999,108.4358347],
  datanla:[11.9011774,108.4488444],tuyenlam:[11.8995542,108.4372983],clay:[11.88257,108.411257],market:[11.9435196,108.4372097]};
const pairs=[['station','palace'],['palace','tung'],['palace','datanla'],['datanla','tuyenlam'],['tuyenlam','clay'],['clay','palace'],['market','palace']];
const names={tuyenlam:'Hồ Tuyền Lâm',clay:'Đường hầm điêu khắc Đà Lạt'};
const radians=n=>n*Math.PI/180;
const straight=(a,b)=>6371*2*Math.asin(Math.sqrt(Math.min(1,Math.sin(radians(b[0]-a[0])/2)**2+Math.cos(radians(a[0]))*Math.cos(radians(b[0]))*Math.sin(radians(b[1]-a[1])/2)**2)));
const collect=process.argv.includes('--collect-osrm');
fs.mkdirSync(dir,{recursive:true});
const rawFile=path.join(dir,'osrm-reference.json');
const raw=collect?[]:fs.existsSync(rawFile)?JSON.parse(fs.readFileSync(rawFile,'utf8')):[];
if(collect) for(const [from,to] of pairs) {
  const coordinate=p=>`${p[1]},${p[0]}`;
  const url=`https://router.project-osrm.org/route/v1/driving/${coordinate(points[from])};${coordinate(points[to])}?overview=false&steps=false`;
  try {
    const response=await fetch(url,{signal:AbortSignal.timeout(15000),headers:{'User-Agent':'TravelPlanner-DalatCalibration/1.0'}});
    if(!response.ok)throw Error('HTTP '+response.status);
    const body=await response.json();
    raw.push({from,to,url,observedAt:new Date().toISOString(),status:body.code==='Ok'?'reference_only':'unavailable',response:body});
  } catch(error) { raw.push({from,to,url,observedAt:new Date().toISOString(),status:'unavailable',error:String(error.message)}); }
}
if(collect)fs.writeFileSync(rawFile,JSON.stringify(raw,null,2)+'\n');
const samples=pairs.map(([from,to])=>{
  const rule=profile.distanceRules?.find(r=>r.from===names[from]&&r.to===names[to]&&
    straight(points[from],[r.fromLatitude,r.fromLongitude])<=r.maxEndpointKm&&straight(points[to],[r.toLatitude,r.toLongitude])<=r.maxEndpointKm);
  const km=straight(points[from],points[to]),lowerKm=km*(rule?.lower??profile.distanceFactorLower),upperKm=km*(rule?.upper??profile.distanceFactorUpper);
  const reference=raw.find(r=>r.from===from&&r.to===to), route=reference?.status==='reference_only'?reference.response.routes?.[0]:null;
  const nearest=reference?.response?.waypoints?.map(w=>w.distance)||[];
  // A distant snap changes which location was routed, so exclude it from coverage statistics.
  const eligible=!!route&&nearest.length===2&&nearest.every(d=>Number.isFinite(d)&&d<=100);
  return {from,to,coordinates:[points[from],points[to]],straightKm:km,lowerKm,upperKm,
    lowerDrivingMinutes:Math.ceil(lowerKm/profile.speedUpperKph*60),upperDrivingMinutes:Math.ceil(upperKm/profile.speedLowerKph*60),
    bufferMinutes:profile.bufferMinutes,referenceStatus:reference?.status||'not_collected',snapMeters:nearest,
    referenceKm:route?route.distance/1000:null,referenceDrivingMinutes:route?route.duration/60:null,
    eligibleReference:eligible,rule:rule?.referenceId||null,distanceCovered:eligible?route.distance/1000>=lowerKm&&route.distance/1000<=upperKm:null,
    distanceCoveredBefore:eligible?route.distance/1000>=km*previous.distanceFactorLower&&route.distance/1000<=km*previous.distanceFactorUpper:null};
});
const eligible=samples.filter(s=>s.eligibleReference);
const report={profileVersion:profile.version,pointBasis:'Public representative coordinates from trip 45; not verified entrances.',
  referenceBasis:'OSRM public demo, OSM-based, no dataset-age guarantee, no traffic or independent observed trips. Do not use to certify access or auto-fit parameters.',
  temporalCalibrationStatus:'not_calibrated_no_observed_trip_times',parametersChangedAutomatically:false,
  eligibleReferences:eligible.length,coveredDistancesBefore:eligible.filter(s=>s.distanceCoveredBefore).length,coveredDistances:eligible.filter(s=>s.distanceCovered).length,
  evaluation:'In-sample coverage only; not an independent validation or observed-time accuracy score.',samples};
fs.writeFileSync(path.join(dir,'route-benchmark.json'),JSON.stringify(report,null,2)+'\n');
console.log(JSON.stringify({profile:profile.version,samples:samples.length,eligibleReferences:eligible.length,coveredDistances:report.coveredDistances,temporalCalibrationStatus:report.temporalCalibrationStatus}));

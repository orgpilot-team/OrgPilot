import { ProductHttpError } from '../../shared/api/product-http'

// First-install is the separate, administrator-only setup protocol documented
// in PRODUCT_SETUP; provisioning credentials remain outside the analytical web-v1 contract.
export type FirstInstallAccess = {state:'available'|'resume';operationId:string|null;organizationName:string|null;
  managerName:string|null;username:string|null}
export async function readFirstInstallAccess(signal:AbortSignal):Promise<FirstInstallAccess|null>{
  const response=await fetch('/api/account/first-install',{credentials:'same-origin',cache:'no-store',redirect:'manual',
    headers:{Accept:'application/json'},signal:AbortSignal.any([signal,AbortSignal.timeout(10_000)])})
  if(response.status===403||response.status===404||response.status===401)return null
  if(!response.ok)throw new ProductHttpError(response.status)
  const value=await response.json() as FirstInstallAccess
  if(!value||typeof value!=='object'||!['available','resume'].includes(value.state)||
    (value.state==='available'?[value.operationId,value.organizationName,value.managerName,value.username].some(v=>v!==null):
      ![value.operationId,value.organizationName,value.managerName,value.username].every(v=>typeof v==='string'&&v.trim())))
    throw new Error('Invalid first-install state')
  return value
}
export async function confirmFirstInstall(token:string,body:{operationId:string;organizationName:string;
  managerName:string;username:string;temporaryPassword:string;confirmed:boolean},signal:AbortSignal){
  const response=await fetch('/api/account/first-install',{method:'POST',credentials:'same-origin',cache:'no-store',redirect:'manual',
    headers:{'Content-Type':'application/json','X-OrgPilot-Antiforgery':token},body:JSON.stringify(body),
    signal:AbortSignal.any([signal,AbortSignal.timeout(60_000)])})
  if(response.status!==204)throw new ProductHttpError(response.status)
}

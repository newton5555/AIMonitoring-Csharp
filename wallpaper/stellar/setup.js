'use strict';
const form=document.getElementById('connect'),key=document.getElementById('key'),status=document.getElementById('status');
form.addEventListener('submit',async e=>{
  e.preventDefault();
  const token=key.value.trim();
  key.value='';
  try {
    const response=await fetch('/wallpaper/session',{method:'POST',credentials:'same-origin',
      headers:{Authorization:'Bearer '+token,'X-Stellar-Client':'1'}});
    if(!response.ok){status.textContent=response.status===401?'密钥无效，请检查当前服务的 API 密钥。':'连接失败：'+response.status;return;}
    location.replace('/wallpaper/');
  } catch {status.textContent='无法连接本地监控服务。';}
});
document.getElementById('disconnect').addEventListener('click',async()=>{
  try{const r=await fetch('/wallpaper/disconnect',{method:'POST',credentials:'same-origin',headers:{'X-Stellar-Client':'1'}});status.textContent=r.ok?'已断开此浏览器的壁纸授权。':'断开失败。';}catch{status.textContent='服务不可用。';}
});

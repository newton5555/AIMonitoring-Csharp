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

// Native bootstrap: consume the fragment once, remove it before making any request.
(async () => {
  const pair = new URLSearchParams(location.hash.slice(1)).get('pair');
  if (!pair) return;
  history.replaceState(null,'',location.pathname);
  try {
    const response = await fetch('/wallpaper/pair',{method:'POST',credentials:'same-origin',
      headers:{'X-Stellar-Client':'1','X-Stellar-Pair':pair}});
    if (response.ok) location.replace('/wallpaper/');
    else status.textContent = '自动授权未完成，请重新启动自动模式或使用本地 API 密钥。';
  } catch { status.textContent = '无法连接本地服务。'; }
})();

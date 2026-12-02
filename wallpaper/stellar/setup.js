'use strict';

const form = document.getElementById('connect');
const code = document.getElementById('code');
const status = document.getElementById('status');
const entry = new URLSearchParams(location.hash.slice(1));
const returnHash = new URLSearchParams();
if (entry.get('we') === '1') {
  returnHash.set('we','1');
  if (entry.has('props')) returnHash.set('props',entry.get('props'));
  if (entry.get('status') === '1') returnHash.set('status','1');
}
const returnFragment = returnHash.size ? '#' + returnHash.toString() : '';

document.getElementById('keypad').addEventListener('click', event => {
  const button = event.target.closest('button');
  if (!button) return;
  if (button.hasAttribute('data-clear')) code.value = '';
  else if (button.hasAttribute('data-backspace')) code.value = code.value.slice(0, -1);
  else if (code.value.length < code.maxLength) code.value += button.dataset.digit;
});

async function pair(value) {
  try {
    const response = await fetch('/wallpaper/pair', {
      method: 'POST',
      credentials: 'same-origin',
      headers: { 'X-Stellar-Client': '1', 'X-Stellar-Pair': value }
    });
    if (response.ok) location.replace('/wallpaper/' + returnFragment);
    else if (response.status === 401) status.textContent = '配对码无效或已过期。请在托盘连接设置中获取新码。';
    else status.textContent = '连接失败，请稍后重试。';
  } catch {
    status.textContent = '无法连接本地服务。';
  }
}

form.addEventListener('submit', async event => {
  event.preventDefault();
  const value = code.value;
  code.value = '';
  await pair(value);
});

document.getElementById('disconnect').addEventListener('click', async () => {
  try {
    const response = await fetch('/wallpaper/disconnect', {
      method: 'POST',
      credentials: 'same-origin',
      headers: { 'X-Stellar-Client': '1' }
    });
    status.textContent = response.ok ? '已断开此浏览器的壁纸授权。' : '断开失败。';
  } catch {
    status.textContent = '服务不可用。';
  }
});

const launchCode = new URLSearchParams(location.hash.slice(1)).get('pair');
if (launchCode) {
  history.replaceState(null, '', location.pathname + returnFragment);
  void pair(launchCode);
}

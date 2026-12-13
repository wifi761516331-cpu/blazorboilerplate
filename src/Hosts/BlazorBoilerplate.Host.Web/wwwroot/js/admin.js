// BlazorBoilerplate 管理后台交互脚本
// 折叠语义对齐 Smartstore：body.sidebar-expanded = 宽栏（默认窄栏），
// 状态记忆于 localStorage（key: sf.admin.sidebar）。
(function () {
    'use strict';

    var KEY = 'sf.admin.sidebar';

    window.sfAdmin = {
        // 恢复记忆状态（App.razor 内联脚本已先行处理，此处兜底）
        init: function () {
            try {
                document.body.classList.toggle('sidebar-expanded', localStorage.getItem(KEY) === 'expanded');
            } catch (e) { /* 存储不可用时保持默认窄栏 */ }
        },
        toggle: function () {
            var body = document.body;
            body.classList.toggle('sidebar-expanded');
            try {
                localStorage.setItem(KEY, body.classList.contains('sidebar-expanded') ? 'expanded' : '');
            } catch (e) { /* ignore */ }
        },
        mobileToggle: function () {
            document.body.classList.toggle('sf-nav-open');
        },
        // 同源 fetch（登录/登出等 BFF 端点，浏览器自动带 Cookie）
        postJson: async function (url, payload) {
            var response = await fetch(url, {
                method: 'POST',
                headers: { 'Content-Type': 'application/json' },
                body: JSON.stringify(payload),
                credentials: 'same-origin'
            });
            var text = await response.text();
            var data = null;
            try { data = text ? JSON.parse(text) : null; } catch (e) { data = null; }
            return { ok: response.ok, status: response.status, data: text || null };
        },
        // Blob 下载（文件模块：前端经 HttpClient 取回内容后交由本函数落盘，
        // 认证头由 HttpClient 统一携带，避免浏览器直开 URL 缺 token 被 401）
        downloadFile: function (fileName, contentType, base64) {
            var bytes = Uint8Array.from(atob(base64), function (c) { return c.charCodeAt(0); });
            var blob = new Blob([bytes], { type: contentType || 'application/octet-stream' });
            var url = URL.createObjectURL(blob);
            var link = document.createElement('a');
            link.href = url;
            link.download = fileName || 'download';
            document.body.appendChild(link);
            link.click();
            document.body.removeChild(link);
            setTimeout(function () { URL.revokeObjectURL(url); }, 1000);
        },
        // 获取浏览器当前所在地区的时区（IANA ID 与相对 UTC 偏移分钟数）
        getTimeZoneInfo: function () {
            var id = '';
            try { id = Intl.DateTimeFormat().resolvedOptions().timeZone || ''; } catch (e) { }
            return { id: id, offsetMinutes: -new Date().getTimezoneOffset() };
        },
        // 应用当前用户的主题色与色弱模式
        applyTheme: function (primaryColor, colorWeak) {
            try {
                if (primaryColor) {
                    document.documentElement.style.setProperty('--sf-primary-color', primaryColor);
                    document.documentElement.style.setProperty('--ant-primary-color', primaryColor);
                }
                document.documentElement.classList.toggle('sf-color-weak', !!colorWeak);
            } catch (e) { }
        }
    };

    window.sfAdmin.init();
})();

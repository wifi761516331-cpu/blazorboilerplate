/*
 * 实时通知 Hub 客户端（平台底层能力，双端 Server/WASM 通用）。
 * 依赖 signalr.min.js（window.signalR UMD 全局）。
 * 只连 Web 同源 /hubs/notifications，由宿主 BFF 代理注入 token；
 * 强制 LongPolling——同源代理只转发普通 HTTP，不做 WebSocket 升级帧。
 */
(function () {
  "use strict";

  var connection = null;
  var callbacks = [];
  var starting = null;

  function ensureConnection() {
    if (connection) return connection;
    var signalR = window.signalR;
    if (!signalR) throw new Error("signalr.min.js 未加载");

    connection = signalR
      .HubConnectionBuilder()
      .withUrl("/hubs/notifications", {
        transport: signalR.HttpTransportType.LongPolling,
        withCredentials: true
      })
      .withAutomaticReconnect([0, 2000, 10000, 30000])
      .build();

    connection.on("notificationReceived", function (notification) {
      callbacks.slice().forEach(function (cb) {
        try { cb(notification); } catch (e) { console.error("通知回调异常", e); }
      });
    });

    connection.onreconnecting(function () {
      console.info("实时通知连接重连中…");
    });
    connection.onreconnected(function () {
      console.info("实时通知连接已恢复");
    });
    connection.onclose(function () {
      console.info("实时通知连接已关闭");
    });
    return connection;
  }

  window.sfNotificationHub = {
    /** 注册通知回调；返回取消注册函数。 */
    on: function (callback) {
      if (typeof callback !== "function") return function () {};
      callbacks.push(callback);
      return function () {
        var i = callbacks.indexOf(callback);
        if (i >= 0) callbacks.splice(i, 1);
      };
    },

    /** 建立连接（幂等，并发共享同一个 Promise）。 */
    start: function () {
      if (starting) return starting;
      var conn = ensureConnection();
      if (conn.state === window.signalR.HubConnectionState.Connected ||
          conn.state === window.signalR.HubConnectionState.Connecting) {
        return Promise.resolve();
      }
      starting = conn.start()
        .then(function () { console.info("实时通知连接已建立"); })
        .catch(function (err) { console.warn("实时通知连接建立失败", err); })
        .finally(function () { starting = null; });
      return starting;
    },

    /** 供 Blazor 组件接入：注册一个 .NET 对象引用作为通知回调，并建立连接。 */
    startWithDotNet: function (dotnetRef) {
      this.on(function (n) {
        try { dotnetRef.invokeMethodAsync("OnNotificationReceived", n); }
        catch (e) { console.warn("通知回调 .NET 调用失败", e); }
      });
      return this.start();
    },

    /** 断开连接。 */
    stop: function () {
      if (!connection) return Promise.resolve();
      return connection.stop().catch(function () {});
    },

    state: function () {
      return connection ? connection.state : "Disconnected";
    }
  };
})();

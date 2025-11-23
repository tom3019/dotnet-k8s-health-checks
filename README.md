# Kubernetes 探針教學 (Liveness / Readiness / Startup)

本文件簡要介紹 Kubernetes 三種常見探針（liveness、readiness、startup）的機制、用途與實作重點，並說明每種探針應該檢查服務的哪些面向。

## 概念總覽

- Liveness Probe：檢查容器是否「活著」。若檢查失敗，Kubernetes 會重啟該容器。
- Readiness Probe：檢查容器是否「準備好提供服務」。若檢查失敗，該 Pod 會從 Service 的 Endpoints 中剔除，不會接收流量。
- Startup Probe：用於較慢啟動的應用，避免啟動期間被 liveness 判定為失敗。若 startup 成功後會啟用 liveness 檢查。

## 表格：每種探針應檢查的重點

| 探針 | 應檢查的服務面向 | 失敗後的效果 |
|---|---|---|
| Liveness (存活) | 檢查進程是否卡死、是否陷入無限迴圈、主要資源是否不可回復（例如主線程崩潰） | 容器被重啟（Restart） |
| Readiness (就緒) | 檢查是否已完成啟動流程、依賴（DB、外部服務）是否連通、是否載入必要資源（cache、config） | Pod 從 Service Endpoints 移除，不接流量 |
| Startup (啟動) | 檢查應用的啟動邏輯是否完成（例如 migrations、依賴初始化） | 在成功前暫停 liveness 的重啟判斷，避免未完成啟動就被重啟 |

## 實作建議與範例

1. Web 應用：
   - readiness 用 /probe/ready（或 /health/ready），檢查 DB、Redis 與必要依賴是否可連通
   - liveness 用 /probe/live（或 /health/live），僅檢查應用主進程是否回應（避免做耗時檢查）

2. 非同步啟動或耗時初始化應使用 startup probe，將 liveness 延後生效。

3. Exec 探針適合需要檢查內部狀態或檔案的情境，但命令應簡短且快速完成。

### 範例（YAML 片段）

使用 Markdown 的 code 區塊呈現 Deployment 裡 container.probes 的範例。路徑已依專案中 Program.cs 的 mapping 調整為 /probe/live、/probe/startup 與 /probe/ready：

```yaml
# Deployment - container 的 probes 範例
livenessProbe:
  httpGet:
    path: /probe/live
    port: 8080 
  initialDelaySeconds: 10
  periodSeconds: 10
  timeoutSeconds: 2
  failureThreshold: 3

readinessProbe:
  httpGet:
    path: /probe/ready
    port: 8080
  initialDelaySeconds: 5
  periodSeconds: 5
  timeoutSeconds: 2
  failureThreshold: 3

startupProbe:
  httpGet:
    path: /probe/startup
    port: 8080
  failureThreshold: 30
  periodSeconds: 10
```

## Startup 與 Readiness 的檢查項目（範例程式碼）

以下說明各探針在專案中分別檢查的重點，並附上對應的程式碼範例（節錄）：

- Liveness：輕量回應，僅回傳應用狀態（對應 /probe/live）。

- Startup：啟動期間檢查長耗時或初始化依賴，範例包含 DB、Redis、Kafka。

```csharp
// Program.cs - 註冊 Startup health check
builder.Services.AddHealthChecks()
    .AddCheck<StartupHealthCheck>("startup", tags: new[] { "startup" });

app.MapHealthChecks("/probe/startup", new HealthCheckOptions { Predicate = c => c.Tags.Contains("startup") });
```

```csharp
// StartupHealthCheck.cs - 節錄
public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
{
    // Database
    await DatabaseConnectionCheckAsync(cancellationToken); // open + simple query

    // Redis
    await RedisConnectionCheckAsync(cancellationToken);

    // Kafka
    await KafkaConnectionCheckAsync(cancellationToken);

    return HealthCheckResult.Healthy("All dependencies initialized.");
}
```

- Readiness：確認是否準備接收流量，做快速且輕量的依賴可達性檢查（對應 /probe/ready）。在優雅退出時可回傳 Unhealthy 以排空流量。

```csharp
// Program.cs - 註冊 Readiness health check 與 endpoint
builder.Services.AddHealthChecks()
    .AddCheck<ReadinessHealthCheck>("readiness", tags: new[] { "readiness" });

app.MapHealthChecks("/probe/ready", new HealthCheckOptions { Predicate = c => c.Tags.Contains("readiness") });
```

```csharp
// ReadinessHealthCheck.cs - 節錄
public static volatile bool IsShutdownInitiated = false;
public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
{
    if (IsShutdownInitiated)
    {
        return HealthCheckResult.Unhealthy("App is stopping");
    }

    // quick DB check (SELECT 1)
    await DatabaseConnectionCheckAsync(cancellationToken);

    // Redis quick check (Ping)
    await redis.GetDatabase().PingAsync();

    return HealthCheckResult.Healthy("Ready: dependencies are reachable.");
}
```

實作重點摘要：
- Startup 做完整初始化檢查（包含 Kafka topic 等），Readiness 做快速可達性檢查以決定是否接流量。 
- Liveness 保持極度輕量以避免誤判導致不必要的重啟。

## 優雅退出（Graceful Shutdown）

為了避免在 Kubernetes 中直接終止 Pod 導致連線中斷或資料遺失，建議在接收到終止訊號（例如 SIGTERM）時採取下列步驟：

1. 將 Readiness 設為 Unhealthy，讓 Pod 立即從 Service 的 Endpoints 中移除以停止接收新流量。
2. 等待一段排空（drain）時間，讓 Load Balancer 與已建立連線的客戶端完成目前的請求。
3. 執行必要的清理與釋放資源後結束應用程序。

以下為本專案的範例實作（節錄自 Program.cs）：

```csharp
app.Lifetime.ApplicationStopping.Register(() =>
{
    Console.WriteLine(
        $"[{DateTime.UtcNow:O}] [Lifecycle] SIGTERM signal received. Initiating graceful shutdown sequence. Setting Readiness probe status to 'Unhealthy'.");

    // 將 Readiness 設為拒絕狀態
    ReadinessHealthCheck.IsShutdownInitiated = true;

    // Phase 2: Draining Delay
    // "Propagation" 指的是 K8s Endpoints 更新擴散到所有 Node 和 Load Balancer 的過程
    Console.WriteLine(
        $"[{DateTime.UtcNow:O}] [Lifecycle] Pausing for 10 seconds to allow load balancer propagation and connection draining...");

    // 等待 K8s 更新網路規則
    Thread.Sleep(TimeSpan.FromSeconds(10));

    // Phase 3: Termination
    Console.WriteLine(
        $"[{DateTime.UtcNow:O}] [Lifecycle] Drain period completed. Proceeding with resource cleanup and application termination.");
});
```

實作要點：

- ReadinessHealthCheck 需支援靜態旗標（或其他可被外部變更的機制）來在 shutdown 時回傳 Unhealthy，使 Kubernetes 盡快將 Pod 從負載池移除。
- Drain 時間應根據應用的最大處理時長與外部負載情境調整（例如 10-30 秒或更長）。
- 若有長時間的清理工作，應考慮在 TerminationGracePeriod 與 PodPreStop hook 中妥善配置，以避免容器被 Kubernetes 強制終止。

## 總結

正確區分三種探針的責任能顯著提升應用在 Kubernetes 中的穩定性：
- 用 startup 解決啟動慢導致的誤判；
- liveness 確保容器能自我療癒（Crash & Restart）；
- readiness 控制流量路由，避免未準備好就處理請求。

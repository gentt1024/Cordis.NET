# 安装与替换 CLR 插件制品

[English](clr-artifacts.md) | 中文

直接加载完整稳定制品，保留共享合同，并通过所属生命周期退出。新进程或 collectible AssemblyLoadContext 不要求复制另一份 bundle。动态 CLR 加载需要普通 .NET 运行时。

**开发分支。** 普通作者继续引用 `Cordis.NET.Clr`；其中的构建资产仍由作者 SDK 生成 Complete。加载已准备模块只需产品声明的运行时和依赖。使用下述包管理、源码求值或完成指针订阅 API 的 Host 还需引用同批的 `Cordis.NET.Clr.Toolchain` 并重新编译。

## 选择 Host 运行时

<a id="选择开发-host-的运行时"></a>

Cordis.NET `0.2.2-alpha.2`（当前源码）已全面统一至 **`.NET 11`**——使用 SDK `11.0.100`（C# 14）构建，交付单一 `net11.0` 包与工具，不提供 `net10.0` 多目标编译。消费 `0.2.2-alpha.2` 的 Host 与插件必须将目标框架设为 `<TargetFramework>net11.0</TargetFramework>` 并运行在 `.NET 11` 运行时上（`net10.0` 工程在还原 `0.2.2-alpha.2` 包时会因 `NU1202` 失败）。

- **为什么将 `.NET 11` 设为唯一基线：**需要动态加载和进程内热替换 CLR 插件的长驻 Host 依赖可靠的可回收 `AssemblyLoadContext` 回收机制。在 `.NET 10` 上，`TypeDescriptor` 的静态缓存可能持有可回收类型，阻止旧代程序集回收（[dotnet/runtime#30656](https://github.com/dotnet/runtime/issues/30656)）；`.NET 11` 已修复该缓存持根机制（[dotnet/runtime#114619](https://github.com/dotnet/runtime/pull/114619)）。启动后可通过 `System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription`（应显示 `.NET 11.x`）或 `Environment.Version` 核对实际运行时。
- **`.NET 11` 上卸载回收与物理删除仍是两层独立边界：**`.NET 11` 并不保证所有 `AssemblyLoadContext` 必然回收——残留的托管引用（委托、`Type` 引用、未结束任务或事件订阅）仍会保持 `AssemblyLoadContext` 存活并阻止 GC 回收。与之独立的是操作系统文件句柄限制（例如 Windows 打开句柄）：即使弱引用已显示 ALC 回收完成，文件句柄仍可能阻止影子目录或保留文件的物理删除。停止使用方后，请分别观察卸载请求、弱引用状态与物理删除结果。
- **历史版本 `0.2.2-alpha.1`（`.NET 10`）兼容说明：**已发布的 `0.2.2-alpha.1`（SDK `10.0.114` 构建）交付 `net10.0` 包，可由 `net10.0` 与 `net11.0` Host 共同引用。仍停留在 `0.2.2-alpha.1` 的消费者在动态 CLR 热替换场景下仍优先推荐设置 `<TargetFramework>net11.0</TargetFramework>`；对于已有 `net10.0` 可执行 Host，`RollForward=Major` 在同时安装 `.NET 10` 与 `.NET 11` 时仍优先选择 `.NET 10`（仅在缺少 `.NET 10` 时回退前滚到 `.NET 11`），而在受控环境中需使用 `RollForward=LatestMajor` 才会选用已安装的最高主版本运行时。继续使用 `0.2.2-alpha.1` 时请参阅 [v0.2.2-alpha.1 对应文档](https://github.com/gentt1024/Cordis.NET/blob/v0.2.2-alpha.1/docs/clr-artifacts.zh.md)。

插件与共享合同须兼容 Host，源码插件使用受支持的 SDK 构建。长驻开发 Host 可在准备下一次替换前限制待清理影子目录的数量和总字节数。达到预算时继续提供当前实现，并报告最老的待清理目录及卸载状态。释放已知持有者后再试清理。在开发空窗显式请求 GC 可以辅助诊断引用滞留，会造成进程级暂停。物理清理没有确定时限。

## 从源码目录运行插件

使用开发版 Cordis.NET.Clr，将 `cordis.plugin.json` 放在入口工程旁。如果根目录有多个工程，在该文件的 `project` 字段指定相对入口工程路径。入口工程在根目录下的子目录时，在工程里将 `CordisLocalPluginRoot` 设为源码根。插件入口选择单一目标框架。

运行 `dotnet build -c Debug`，或在 IDE 中选择同一配置。完成目标收集 SDK 运行文件、SDK 生成的独立 PDB、deps 文件、私有依赖、模型和已声明的 Web 输出。其他资产用 `CordisLocalFile` 声明，并设置相对 `TargetPath`。将必须成功的生成步骤列入 `CordisLocalOutputDependsOn`，这样生成失败就不会发布该模块的新输出。纯 CLR 工程只需要 .NET SDK。

无修改构建也会计算 SDK 选定输入的哈希，并在复用前核验现有目录。内容身份相同时保留完成指针，只有新身份需要复制文件。如果该目录损坏，先停止所有使用它的消费者，移除损坏的那一代，再用相同配置构建以重新生成。.NET SDK 在 MSBuild 进程内完成这些步骤，桌面版 Visual Studio MSBuild 通过 `dotnet` 调用同一工具。

`ClrLocalProject.QueryAsync(root, configuration)` 查询包 ID、入口工程与目标框架，不执行构建。`ResolveOutput()` 核验该配置上一次完成的运行输出。MSBuild 调用方可查询 `CordisGetLocalOutput`。输出缺失或损坏会得到诊断。模块完成回执只覆盖该工程。启动器须等整次构建成功退出后再启动。若自定义目标安排在模块完成之后，它可能在模块指针更新后失败。

**尚未发布。** CLI 从调用者当前目录查找相对源码路径；在线登记从 Host 策略指定的工作区查找。两者均以持有声明的 profile 的 `package.json` 所在目录为基准保存 link，使用 `/` 分隔符。例如，同级的 `profile/` 与 `plugin/` 生成 `link:../plugin`。在线登记还保存相对于源码根的入口项目及配置。复制或重新克隆后，须在新位置授权并构建。既有及新建的绝对 link 继续指向固定位置；需要随工作区移动时，可移除后以相对路径重新登记。

## 在运行中的 profile 接管完成输出

为 launch 提供本地路由表和准备回调：

```csharp
var launch = new ProfileLaunch(profile, home, [], installed, toolchain.Bundles)
{
    PreparePackageRoutesAsync = toolchain.PrepareProfileRoutesAsync
};
```

对同一链接项目按原配置成功执行 `dotnet build` 后，调用 `await session.RefreshAsync()`，从结果读取待处理模块，并查询实际活动条目。Fiber 在 Registry 撤销后仍保留原来的 `Registration`，会话据此把清理错误归到实际拥有资源的实现。刷新会核对选中的输出和当前授权，停止受影响的受管实例，发布路由，再应用新组合。如果实例曾清理失败，或在退役后发布路由时出错，会话会报告原错误，并要求重启。路由已经发布后，激活失败属于新代（并遵循 `Failed` Fiber 合同，重复通知不会反复 Apply 同一失败构建）；修正项目并重新构建（或恢复到上一次健康的完成输出）后可再次刷新接管。若有会话之外的活动实例，或逻辑来源根发生变化，可能需要重启 Host。仅开启 profile 文件监听不会自动监听本地构建输出。

开发 Host 如需在普通构建完成后自动接管（可选启用，默认关闭），可在上述 launch 上同时设置 `GetLocalBuildPointersAsync = toolchain.GetLocalBuildPointersAsync`（配合 `PreparePackageRoutesAsync` 与 `LocalSourcePolicy`），并以 `enableHmr: true` 启动会话：

```csharp
var launch = new ProfileLaunch(profile, home, [], installed, toolchain.Bundles)
{
    PreparePackageRoutesAsync = toolchain.PrepareProfileRoutesAsync,
    GetLocalBuildPointersAsync = toolchain.GetLocalBuildPointersAsync
};
```

未提供 `PreparePackageRoutesAsync` 而设置 `GetLocalBuildPointersAsync` 会抛出 `ArgumentException`；未配置 `LocalSourcePolicy` 的 Host 不会监听任何构建指针。每个已选且已授权的 link 仅监听其精确的 `current` 完成指针（Windows 上使用单个源码根监听句柄以保留 `obj` 目录重命名与溢出恢复能力，Unix 使用精确/父目录监听）；Host 不扫描整个源码树，也不负责编译 C#。文件事件仅作为提示进入现有串行 Profile 队列，在退役活动实例前仍会重新核验当前选择、`LocalSourcePolicy` 授权、路径与完整内容身份。每个插件独立发布，不提供跨项目或 solution 级原子发布保证：无改动构建保持原 Fiber，编译失败或损坏回执保留运行中的健康实现，协调期间连续构建会收敛到最新成功发布的 `current`。移除 link、切换配置、撤销权限或释放会话时会正确撤销监听。若整个源码根被替换、系统遗漏通知或权限变化后需要立即复查，请显式调用 `RefreshAsync()` 重新检查选择并重建监听。无论是否开启自动监听，显式 `RefreshAsync()` 始终可用。

对单个 CLR bundle 显式替换代码时，将 `ClrModuleResolver.ReplaceAsync` 与 `Loader.ReplacePluginsAsync` 配合使用。它们先准备整组导出，激活失败时尝试用原始配置恢复先前的实现。不同 bundle 单独登记的 HMR 回调各自报告结果。

## 通过运行中的 Host 登记本地源码

此入口用于受信的开发工作区。用接收 `LocalSourcePolicy` 的 `DotnetPluginToolchain.OpenForRunAsync` 打开 profile，将同一个工具链交给管理服务，并用 `PluginManager.LocalSourceSubject` 从已认证的调用上下文取得稳定主体。相对路径以策略指定的工作区为基准，绝对路径也须在该工作区内。Host 可以自动放行写入者受信的独占工作区，也可以逐项目决定。默认 Host 关闭在线本地源码能力。

使用标准 ASP.NET 挂载入口时，在调用 `MountPluginManagerAsync` 前设置 `CordisManagement.LocalSourceSubject`。从已认证的 HTTP 主体取得稳定标识；无法识别时返回 null。不设置映射时，在线本地源码操作保持关闭。原有操作授权和 generation 检查仍然生效。

| Host 的决定 | 可用事实 |
| --- | --- |
| Read | 在读取源码内容前核对主体、profile、源码根和配置。披露已保存路径也需要此权限。 |
| Evaluate | 在启动 MSBuild 前核对确切入口项目和配置。包 ID 和目标框架在求值完成后取得。 |
| Register | 核对求值身份、完成输出目录及回执标识，或确认项目尚无成功输出。 |
| Activate | 核对 Host 配置选定的完整产物。重开、刷新以 Host 自身身份（subject 为 null）重新询问当前策略。 |

调用 `inspectLocalSource`，传入来源与构建配置。用原请求、返回的 `inspectionId`、新的 `requestId` 和预期 `enabled` 值调用 `registerLocalSource`。本次检查绑定主体、profile 修订、入口项目、配置、求值身份和所选输出，在当前 Host 生命周期内有效。发生冲突后重新检查。首次构建前可以登记为停用，正常 Build 之后再启用。损坏的回执会报错。分别读取持久选择和运行结果，已保存的代码变更可能需要重启。应用结果描述本次请求。后续文件监听刷新可能改变活动条目，断线重连时请重新查询。移除来源会保留作者目录。

若响应丢失，以同一主体调用 `waitForLocalSource`。null 表示当前没有匹配的活动请求。先用 `readRegisteredLocalSource` 查持久来源、用 `listPlugins` 查运行状态，再决定后续操作。`cancelLocalSource` 能取消准备阶段；进入提交阶段后可能返回 too-late。

Host 选择 dotnet 工具和查询参数。`-noAutoResponse` 排除自动响应文件；项目 imports、属性函数和 SDK 配置仍以 Host 账户权限求值。授予 Evaluate 或 Activate 前，要确认这些输入及产物的写入者受信。回执校验消费的字节，保存的链接标识下次需要重新授权的来源。若共享写入者不受信，需要另外控制快照或执行环境。[Microsoft 的 MSBuild 安全建议](https://learn.microsoft.com/visualstudio/msbuild/msbuild-security-best-practices)

## 准备包与 Host

<a id="标准包工作流"></a>

构建普通插件 NuGet 包，包含 `cordis.plugin.json`、私有依赖、资源及所需 Worker 制品；应用数据放在代码目录外。准备使用选定的 .NET SDK 和包含完整依赖集的显式源。[ManagedPlugin](../examples/ManagedPlugin/README.zh.md) 与 [ManagedApplication](../examples/ManagedApplication/README.zh.md)提供包和 Host。

创建 `ClrModuleResolver(sharedContracts: [...])`，传入 Host 的精确附加合同程序集，再创建 `DotnetPluginToolchain(profileDirectory, resolver, sources)`。将 `toolchain.Bundles` 交给 `ProfileLaunch.LocalBundles`，使用 `session.ConfigurationOperations`。toolchain 管理获取、准备、文件回执、发布和保留目录，应用管理源选择、构建审批与业务就绪。

**尚未发布。** 使用私有源时，Host 在接收请求前调用一次 `toolchain.UseNuGetSettings(NuGet.Configuration.Settings.LoadDefaultSettings(trustedApplicationDirectory), trustedApplicationDirectory)`。应用控制该配置层级，继续使用已有端点准入清单。NuGet 提供源名、凭据、禁用状态和最具体的映射。网络源使用 HTTPS，每个获准端点应对应明确的已启用来源。旧 Host 入口继续匿名。CLI 读取调用用户当前目录的配置层级，`--source` 可指定已启用的源名。 SDK 还原可以使用可信配置中保存的凭据，或获准源的标准 `NuGetPackageSourceCredentials_{name}` 环境变量。还原子进程只继承白名单内的变量，配置宏引用的任意环境变量不在此保证内。若要跨图复用已填充且可信的 NuGet 包目录，可将其作为本地源显式准入，并纳入适用的来源映射。各图分别保留还原结果和输出目录。 签名策略要求包已签名时，Unix Host 需要启用 NuGet 进程内签名验证（`DOTNET_NUGET_SIGNATURE_VERIFICATION=true`）。NuGet 无法验证时，准备阶段拒绝将根包放入还原缓存。

将同一个绝对目录传给 NuGet 原生发现与 SDK 还原，保留调用时的尾部分隔符。该目录可以没有配置文件。还原前仍须逐项核对配置文件的顺序和身份。已有单参数重载继续支持可复现的文件配置层级。

在 Windows 上，本地路径的大小写拼写不同时，每个有差异的路径分量都须能确认对应唯一的现有目录项。有大小写冲突或 UNC 共享根拼写不同时，请使用配置中的原始路径。本地目录末尾的分隔符不改变来源。其他平台使用配置路径的原始大小写。URL 路径和查询串保留大小写。

显式选择 HTTP 源会被拒绝。CLI 默认发现来源时保留完整原生映射，从还原入口排除 HTTP。所需包的最高优先级映射包含 HTTP 时拒绝获取。未配置映射时，可显式选择安全来源，或直接提供没有依赖的本地归档。启用映射时，显式归档提供预期根包字节。SDK 从获准的映射源还原，Cordis 在构建审批前将还原的根包与指定文件核对。选择归档不会准入同目录的其他文件。

开发 Host 通过 `Cordis.NET.Clr.Toolchain` 还原 NuGet.Client 依赖图。交互式凭据提供程序、客户端证书和完整签名信任链仍待验收。独立的发布进程仍有该操作系统用户的文件访问权限。

检查记录归档内容身份；准备阶段核对根归档后，使用 `publish --no-restore` 执行已批准的包 targets。传递 targets 同属本次批准。构建环境不接收获取阶段转发的源凭据，但构建代码仍可读取同一 OS 身份有权访问的文件。已覆盖具名凭据；Provider 登录和客户端证书需要独立验收。


## 安装、发布与启动

1. 以精确版本和显式构建许可调用 InstallPackageAsync。准备阶段在独立 `.cordis/work` 输出中执行一次 SDK 部署 publish，并以插件 DLL 本名写入 AssemblyDependencyResolver 使用的部署依赖清单。产品包装器可在返回准备结果前完成自己的 metadata。
2. toolchain 发布将完整输出移入 `.cordis/packages/<name>/<version>`，在相邻 `.<version>.files.json` 记录文件集与 SHA256 摘要，再验证和注册。回执位于制品树之外，不覆盖已有版本目录或回执；准入和完整准备／发布树比较仍属于安装。
3. 启动在注册代码前核对回执与身份，直接加载稳定目录并复用模块 lease。重复进程验证但不复制；部署缺失、不完整或被修改时失败，不重写回执使其通过。

回执在验证点检测变化，不替代发布者认证，也不提供恶意文件系统沙箱。由 toolchain 之外管理的外部目录通过低层解析器 API 加载，部署所有者须提供完整稳定文件；已安装包的启动仍要求自己的回执。

## 升级、移除与重新安装

升级已安装的 Profile 所有包时，先准备并保存新精确版本，再报告 `restart-required`。当前进程保留旧代码路由，普通配置编辑仍作用于旧实现；监听到的选择变化可在重启前启用或禁用它。重启读取已保存版本，启动失败不自动恢复旧版本。同版本重复安装与替换 installation 所有包仍拒绝。

RemovePackageAsync 取消选择、等待自有 Fiber 结束，再移除 Profile 依赖和解析器引用。改变选择前，GetLoadedModulesAsync 使用登记时的导出名称，从解析器读取实际加载的模块。即使声明文件缺失或损坏，活动模块仍可查询。撤销路由时仍校验已登记的制品和回执。直接或外部 Fiber 导致 `restart-required` 和 `unmanaged-plugin`。toolchain 包装器须转发该查询与 GetRetainedDirectories。撤销后持久化失败时，可重试移除以完成依赖编辑。

移除后可在同会话重新安装并加载新依赖闭包。同版本复用要求有效回执和完全相同的准备内容，另一棵有效树返回 `package-moved`，损坏仍失败。保留文件本身不允许重新启用，不要修改已安装树来强行匹配。

逻辑移除为保留引用、延迟加载、Worker 和其他进程保留字节。PackageChange.Residuals 报告保留版本，包括旧活动版本和等待重启的版本，不表示物理删除。

## 恢复混合 profile 中的 NuGet 包

**尚未发布。** 在混合 profile 中，`cordis plugin --profile P install ID` 准备指定的 NuGet 发行根。`install --packages-only` 准备所有已声明的 NuGet 根，再一次保存它们的图选择。这两个入口均不会求值本地项目，按名称指定 link 会收到错误。某个根准备失败时，已保存的 profile 和 patch 保持原样，重试可复用先前准备好的文件。无参数 `install` 保留原有的完整 profile 恢复行为。所选各根仍须通过来源准入、构建批准及还原图检查。持有所有者原锁、需要首次严格还原时，使用 `install ID --lock-file FILE`。这些操作仅准备部署，不激活运行中的插件。

## 使用所有者提供的原锁首次还原

**尚未发布。** 交付 Profile 的 `package.json`，包括依赖声明及 `dsh.profile.restore` 中的图身份。对每个 NuGet 根，从已选图的 `.cordis/nuget/<小写包 ID>/<图身份>/` 复制原始 `restore/packages.lock.json`，保留完整字节。交付文件可自行命名。

```sh
cordis plugin --profile ./profile --source Trusted --allow-build Example.Tools@1.2.3 install Example.Tools --lock-file ./locks/Example.Tools.json
```

在全新机器上，该命令先使用声明和原锁核对已保存的图身份，再执行 NuGet 锁定还原。每个根分别调用一次，仅为指定根生成本机 assets、回执和输出，保留各项 Profile 选择。对应 API 为 `RestoreProfilePackageFromLockAsync`。来源准入、映射和 SDK 构建审批仍然生效。包缺失、内容改变或还原目标不兼容都会导致失败。已有匹配的稳定输出可以复用。图身份确认锁定的依赖组合；输出由消费者本机构建，运行准入由 Host 决定。

## 离线删除保留文件

对于本地项目，工作区所有者可以在所有使用该输出根的消费者及构建均已退出后，删除已被取代的内容目录。先读取所选配置的 `current` 指针并保留它指向的那一代。单个 Host 撤下路由或观察到 ALC 回收，无法证明共享目录已无人使用。以下命令用于 profile 拥有的安装制品。

先停止所有 Host、Worker 和其他消费者，再调用 `DotnetPluginToolchain.DeleteRetainedArtifactAsync(profileDirectory, name, version)`，或使用 CLI：

```console
cordis delete-retained <profile> <name> <exact-version-or-graph>
```

Profile 仍引用精确版本时拒绝删除，CLI 还拒绝运行中的标准 CLI Host。API 在检查引用与删除期间持有既有 `package.json.cordis-lock` 写锁，拒绝冲突的协调写入者；manifest 损坏或不可读时保留制品。部署所有者须排除忽略该协议的外部消费者与写入者。失败报告剩余路径，不进行自动扫描或 GC 触发删除。

## 开发时替换实现代码

<a id="开发与实现-hmr"></a>

每次代码修订发布一个完整目录，在消费者使用期间保留旧输出不变。注册 ClrModuleDefinition，再通过 Loader 替换回调调用 ReplaceAsync。[CLR Probes](../examples/Probes.Clr/Program.cs)使用不同的已准备 V1、V2 目录。

LoadMode 默认为 StableDirectory。仅对之后须原地重建的外部开发目录选择 ShadowCopy；准备前先完成并静止整个构建，复制无法为活动构建创建一致快照。源码和副本不得重叠，bundle 包括私有／原生依赖、Worker 和资源。

ClrUnloadObservation.LoadDirectory 标明退出实例所用目录，稳定加载时 ShadowDirectory 为 null，TryDeleteShadow 不删除稳定源码。显式副本也须等所有消费者停止后再删，托管回收不证明这一前提，原生锁仍可能延迟删除。业务退出、激活、卸载请求、回收和删除分别观察，生产不强制 GC，不同 ALC 不保证原生静态状态独立。

## 检查已准备的替换候选

<a id="检查已经准备的替换候选"></a>

通过 admitCandidate 在撤销前检查实际合同。可选回调取得含别名和非活动导出的注册名称；Remote 的提取工厂遇到未实现 `ITypertArtifactProvider` 的入口会返回 null。同一入口的别名共享模块、插件和该代缓存的贡献，普通解析仍看到已发布代际。

下方集成片段展示切换成功路径，解析器、Loader、Typert loader（`artifacts`）、已准备替换定义和受影响的精确 Loader 请求名均须已存在：

```csharp
await resolver.ReplaceAsync(
    replacements,
    switchFibers: async pairs =>
    {
        await artifacts.SuspendAsync(affectedRequests);
        await loader.ReplacePluginsAsync(pairs);
    },
    admitCandidate: candidate =>
    {
        foreach (var name in candidate.Specifiers)
            if (candidate.GetOrCreateExportFacet<TypertContribution>(
                    name, ModuleExportTypertArtifactResolver.ExtractContribution) is { } contribution)
                CheckApplicationContract(contribution);
        return ValueTask.CompletedTask;
    },
    cancellationToken: cancellationToken);
await artifacts.ResumeAsync(affectedRequests);
```

CheckApplicationContract 是应用策略，输出读取 invocation 的结果 codec ResultSchema，沿用正常惰性投影与诊断。长期保留时复制 JSON Schema 和字符串，不保留插件、codec、delegate 或 Type。

准入失败或切换前取消会退出候选并保留旧映射。切换失败须检查既有恢复结果：仅在确认提交或成功恢复后恢复受影响合同，并保留原失败；该片段不实现应用失败分支。准入结束后 view 关闭，已捕获 CLR 对象仍是有效对象。factory 和 Schema 准备执行可信作者代码，其副作用不在回滚内。已安装包升级仍要求重启，不使用这条开发替换路线。

## 运行 CLR 替换示例

[CLR 控制台宿主](../examples/Probes.Clr/Program.cs)仅引用共享合同与 `Cordis.Clr`，不静态引用 `Probes.Plugin`，直接从两个已准备的夹具目录加载同一份提供者源码：

```console
dotnet build tests/fixtures/ProbeV1/ProbeV1.csproj -c Release
dotnet build tests/fixtures/ProbeV2/ProbeV2.csproj -c Release
dotnet run --project examples/Probes.Clr/Probes.Clr.csproj -c Release -- tests/fixtures/ProbeV1/bin/Release/net11.0 tests/fixtures/ProbeV2/bin/Release/net11.0
```

宿主将精确合同程序集传给 `ClrModuleResolver`，加载 V1、激活两个消费者、将 V1 替换为 V2，并验证两个消费者重新获取绑定调用者的视图。退出码为 0 表示贡献检查、生命周期清理与卸载请求均已完成；GC 回收本身仍可能处于待完成状态。

## 在一个作者包中声明多个 CLR 入口

在 `cordis.plugin.json` 中保留单入口的 `assembly` 与 `entryType` 字段，并通过可选的 `exports` 对象在同一程序集中声明额外子路径，详见[独立多入口夹具](../tests/fixtures/ClrMultiEntry/Plugin.cs)：

```json
{
  "assembly": "IndependentMultiEntry.dll",
  "entryType": "IndependentMultiEntry.First",
  "exports": {
    "./second": "IndependentMultiEntry.Second"
  }
}
```

`DotnetPluginToolchain` 会将包根注册为 `nuget:independentmultientry`，将额外入口注册为 `nuget:independentmultientry/second`。单入口作者无需提供空的 `exports` 表。模块选择与 Cordis 服务 `Provide` 仍是彼此独立的操作。

`ClrModuleResolver` 会将规范化 bundle 目录相同的导出加载到同一个可回收 `AssemblyLoadContext` 中。`StableDirectory` 原地加载保留文件，显式 `ShadowCopy` 共享同一份开发副本；同一已加载 bundle 的所有入口必须使用相同模式。指向同一程序集与入口类型的别名复用同一插件实例，不同入口类型保持独立插件。移除其中一个解析租约不会影响其他导出；最后一个租约移除时才请求 bundle 卸载。移除解析映射前请先停止相关 Fiber。

解析器默认共享 Core 和 Clr.Abstractions。使用 Remote 的宿主应显式传入 `CordisRemote.SharedContracts`，其中还包括 Scope 和 Remote.Abstractions，其他宿主机合同程序集通过 `sharedContracts` 精确传入，插件私有依赖留在 bundle 内。显式注册也可在同一 bundle 目录下选择不同的主程序集：各自贡献依赖解析器，字节相同的副本复用同一依赖，同名但二进制冲突的依赖会在执行工厂前被拒绝（见[多程序集夹具](../tests/fixtures/ClrMultiAssembly/Consumer.cs)）。

替换含多个不同导出的 bundle 时，使用 `ClrModuleResolver.ReplaceAsync` 的字典重载并传入所有已注册请求（含未加载导出和别名）。回调接收 `IReadOnlyList<ModuleReplacement>`（含 `Previous` 与 `Replacement`），允许原本共享同一旧插件的多个导入拆分为不同后继实现。`Entry.Module` 记录实际支撑该条目的导入，修改名称映射不会立即改写它，直到替换或重新启用。持有 `ResolvedModule` 会保留导出的插件，期望可回收卸载前请释放调用方引用。

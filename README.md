# XFramework 开发手册 (Master Guide)

> XFramework 是一套以模块化、高解耦、工具链完备为核心的 Unity 框架。
> 本文档将为您提供框架核心模块、扩展模块及实用工具库的详细说明，帮助您快速搭建现代化的游戏架构。

---

## 1. 架构 (Architecture)
框架在物理与逻辑层被分为两大部分：
- **`Core` (纯 C# 层)**：提供独立于游戏引擎的抽象与底层算法（如状态机、对象池、集合、底层消息中心）。
- **`Runtime` (Unity 层)**：基于 Unity 引擎封装的具体模块实现（如资源管理、实体管理、UI系统）。

**基本原则：**
- 模块生命周期由 `GameEntry` 统一调度。不要散乱地创建"带 MonoBehaviour 的单例"。
- 使用 `[DependenceModule(typeof(OtherModule))]` 定义模块的加载顺序。
- 通过 `ManagerName.Instance` 形式访问各个模块及功能。

### 1.1 架构流程图 (Architecture Flowchart)

```mermaid
flowchart TB
    classDef c_entry fill:#2e3436,color:#fff,stroke:#babdb6,stroke-width:2px;
    classDef c_driver fill:#ce5c00,color:#fff,stroke:#f57900,stroke-width:2px;
    classDef c_mod_core fill:#204a87,color:#fff,stroke:#3465a4,stroke-width:2px;
    classDef c_mod_ext fill:#5c3566,color:#fff,stroke:#75507b,stroke-width:2px;
    classDef c_tool fill:#a40000,color:#fff,stroke:#ef2929,stroke-width:2px;
    classDef c_core fill:#4e9a06,color:#fff,stroke:#8ae234,stroke-width:2px;

    Start(["Unity 引擎启动"]) --> GameEntry:::c_entry

    subgraph RuntimeLayer ["Runtime 层 : 依赖 Unity 引擎的运行环境"]
        direction TB
        GameEntry(("GameEntry <br/>全局唯一大管家")):::c_entry
        
        subgraph Driver ["1. 核心驱动引擎"]
            PM("ProcedureManager"):::c_driver
            Proc(["Procedure 业务流程状态"]):::c_driver
            PM -->|"控制状态流转"| Proc
        end
        
        subgraph Modules ["2. 功能模块集群 (GameModule)"]
            ModPool{"管理器挂载池"}:::c_entry
            
            subgraph CoreMod ["基础核心系统"]
                direction LR
                Res("ResourceManager 资源"):::c_mod_core
                UI("UIManager 界面UI"):::c_mod_core
                Ent("EntityManager 实体"):::c_mod_core
            end
            
            subgraph ExtMod ["业务拓展系统"]
                direction LR
                Sav("SaveManager 存档"):::c_mod_ext
                Dat("XDataTable 配表"):::c_mod_ext
                Snd("SoundManager 音频"):::c_mod_ext
                FSM("FsmManager 状态机"):::c_mod_ext
                Red("XReddotModule 红点"):::c_mod_ext
            end
            
            ModPool -.- Res & UI & Ent
            ModPool -.- Dat & Sav & Snd & FSM & Red
        end
        
        subgraph UnityTools ["3. 引擎侧专用工具链"]
            direction LR
            UUtil("UUtility 高级物理/网格算法"):::c_tool
            Finder("UObjectFinder GUI安全组件查找"):::c_tool
            Console("XCommand 运行时内嵌控制台"):::c_tool
        end
        
        GameEntry ==>|"轮询帧推演"| PM
        GameEntry ==>|"控制生命周期"| ModPool
        
        %% 特性约束关联
        Proc -.->|"[ProcedureUI]<br/>控制面板显隐"| UI
        Proc -.->|"[ProcedureCamera]<br/>控制场景相机"| UnityTools
        Proc -.->|"[ProcedureModule]<br/>提供对应依赖锁"| ModPool
    end

    subgraph CoreLayer ["Core 层 : 不依赖引擎的纯 C# 原生底座"]
        direction LR
        Msg(("MessageManager<br/>全局事件总线")):::c_core
        Task[["XTask<br/>无 GC 并发异步引擎"]]:::c_core
        
        subgraph CSharpTools ["基础算法储备库"]
            direction TB
            Util("Utility 底层计算合集"):::c_core
            Ser("Serialize 极速序列化工具"):::c_core
        end
    end

    %% 发送互动
    RuntimeLayer <==>|"全局跨系统解耦通讯"| Msg
    RuntimeLayer -.->|"Await 移交挂起耗时操作"| Task
```

### 1.2 目录索引 (Quick Links)
| 功能模块           | 源码目录                                                 | 详细介绍                                                                          |
| :----------------- | :------------------------------------------------------- | :-------------------------------------------------------------------------------- |
| **驱动核心**       | [Runtime/Base/Procedure/](./Runtime/Base/Procedure/)     | [流程管理 (`ProcedureManager`)](#2-核心驱动游戏流程-core-driver-proceduremanager) |
| **资源系统**       | [Runtime/Modules/Resource/](./Runtime/Modules/Resource/) | [资源加载 (`ResourceManager`)](#31-资源管理-resourcemanager)                      |
| **实体系统**       | [Runtime/Modules/Entity/](./Runtime/Modules/Entity/)     | [对象池与实体 (`EntityManager`)](#32-实体与对象池-entitymanager)                  |
| **UI 系统**        | [Runtime/Modules/UI/](./Runtime/Modules/UI/)             | [UI 系统 (`UIManager`)](#33-ui-界面系统-uimanager) / [详细说明与规范](./Doc/UI.md) |
| **通信系统**       | [Core/Messenger/](./Core/Messenger/)                     | [消息系统 (`MessageManager`)](#34-消息广播系统-messagemanager)                    |
| **任务系统**       | [Runtime/Modules/Task/](./Runtime/Modules/Task/)         | [异步任务 (`XTask`)](#35-异步与并发处理-xtask)                                    |
| **持久化**         | [Runtime/Modules/Save/](./Runtime/Modules/Save/)         | [存档系统 (`SaveManager`)](#41-存档持久化-savemanager)                            |
| **数据配置**       | [Runtime/Modules/Data/](./Runtime/Modules/Data/)         | [配表系统 (`XDataTable`)](./Doc/XDataTable.md)                                    |
| **状态机**         | [Runtime/Modules/FSM/](./Runtime/Modules/FSM/)           | [有限状态机 (`FSM`)](#36-有限状态机-fsm)                                          |
| **工具库 (Core)**  | [Core/Utility/](./Core/Utility/)                         | [通用工具 (`Utility`)](#51-通用底层-utility)                                      |
| **工具库 (Unity)** | [Runtime/Tools/](./Runtime/Tools/)                       | [引擎工具 (`UUtility`)](#52-引擎特定高级工具-uutility)                            |
| **检查面板**       | [Modules/XInspector/](./Modules/XInspector/)             | [XInspector 数据检查面板](#46-xinspector-数据检查面板)                            |
| **动画工具**       | [XAnimation/Runtime/](./XAnimation/Runtime/)             | [XAnimation 播放系统](./XAnimation/Doc/XAnimation.md)                             |
| **类型工厂**       | [Core/TypeSystem/](./Core/TypeSystem/)                   | [类型别名与实例构造 (`XType`)](#48-类型别名与实例构造-xtype)                      |
| **控制台**         | [Modules/XCommand/](./Modules/XCommand/)                 | [XCommand 控制台与自动化调试](./Modules/XCommand/README.md)                       |
| **编码规范**       | [Doc/](./Doc/)                                           | [XFramework 编码规范](./Doc/CodingStandards.md)                                   |

---

## 2. 核心驱动 (Core Driver: ProcedureManager)
`ProcedureManager` 是 XFramework 的灵魂，它不仅是一个状态机，更是驱动整个游戏生命周期的"指挥官"。

### 2.1 基础流程控制 (MainProcedure)
项目主流程继承 `MainProcedure`。`ProcedureBase` 仅作为主流程与并行根流程共用的生命周期底座，不直接用于项目主流程。

#### 核心生命周期钩子
- **`OnInit()`**: 流程首次创建时触发（全局仅一次），适合初始化不随状态切换改变的数据。
- **`OnEnter(ProcedureBase preProcedure)`**: 进入流程时触发。`preProcedure` 参数指示了来源流程。
- **`OnUpdate()`**: 每帧轮询逻辑。
- **`OnExit()`**: 离开流程时触发。
- **`OnPrepare(Action onReady)`**: **[关键]** 异步准备阶段。
  - 框架在 `OnEnter` 之后会立即调用此方法。
  - 当重写并执行异步操作（如加载特定资源、预置数据）时，必须在完成后调用 `onReady()`。
  - **只有在 `onReady` 执行后**，框架才会通过特性加载该流程依赖的 `Module` 和显示 `UI`。

#### 进阶功能
- **事件自动绑定**: `ProcedureBase` 和 `SubProcedureBase` 会在进入时自动注册类内的 `[EventListener]` 方法，退出时自动注销。
- **内置子流程 (SubProcedure)**: 
  - 支持在大流程内部进行二次状态拆分（如：战斗流程中的"部署"、"开战"、"结算"）。
  - 使用 `ChangeSubProcedure<T>(args)` 进行内部切换。
  - 根流程退出时会退出并清空当前子流程；缓存的根流程再次进入后，可以重新触发子流程的完整生命周期。
- **全局重置 (ChangeProcedure(null))**: 
  - 当切换到空流程时，框架按 Overlay、并行根、旧主流程的顺序退出，并清理所有 `Procedure` 生命周期绑定的模块及 UI 面板。

#### 强类型进入参数

需要业务参数的普通主流程继承 `MainProcedureWithRequest<TRequest>`。Request 推荐使用实现 `IProcedureEnterRequest` 的 `readonly struct`，流程通过 `OnEnter(in TRequest request)` 接收：

```csharp
public readonly struct BattleProcedureRequest : IProcedureEnterRequest
{
    public BattleProcedureRequest(int levelId)
    {
        LevelId = levelId;
    }

    public int LevelId { get; }
}

public class BattleProcedure : MainProcedureWithRequest<BattleProcedureRequest>
{
    public int LevelId { get; private set; }

    protected override BattleProcedureRequest CreateDefaultEnterRequest()
    {
        return new BattleProcedureRequest(1);
    }

    protected override void OnEnter(in BattleProcedureRequest request)
    {
        LevelId = request.LevelId;
    }
}

ProcedureManager.Instance.ChangeProcedure<BattleProcedure>(new BattleProcedureRequest(1001));
ProcedureManager.Instance.ChangeProcedure<BattleProcedure>(); // 使用 CreateDefaultEnterRequest()
```

显式 Request 会在退出旧流程前校验：目标必须实现 `IProcedureWithRequest`（通常直接继承 `MainProcedureWithRequest<TRequest>`），且 Request 类型必须完全一致。进入顺序为 `OnEnter(ProcedureBase preProcedure)` → `OnEnter(in TRequest request)` → `OnPrepare()`。切换到当前同类型流程仍为幂等操作，不会重新分发 Request。

> 当前强类型 Request 仅支持普通主流程，不与 `SceneProcedureBase` 组合。

#### 三层流程模型

`ProcedureManager` 同时管理三类互相独立的活跃流程：

1. **主流程 (`MainProcedure`)**：始终最多一个，优先级固定为 `0`，通过 `ChangeProcedure<T>()` 切换。`ChangeProcedure` 只接受 `MainProcedure`；请求切换到当前主流程类型是幂等操作，不会清理并行根或 Overlay。
2. **并行根 (`ParallelProcedureBase`)**：可同时存在多个，不是主流程的子流程。每个类型必须显式声明正数 `[ParallelProcedurePriority(priority)]`，运行期间优先级不可重复。
3. **Overlay (`ProcedureOverlayBase`)**：始终最多一个，拥有最高优先级，适合可从任意主流程临时进入的小游戏或覆盖玩法。

并行根通过以下接口管理：

```csharp
ProcedureManager.Instance.StartParallelProcedure<TavernProcedure>();
ProcedureManager.Instance.TryGetParallelProcedure<TavernProcedure>(out TavernProcedure tavern);
ProcedureManager.Instance.StopParallelProcedure<TavernProcedure>();
ProcedureManager.Instance.StopAllParallelProcedures();
var active = ProcedureManager.Instance.CurrentParallelProcedures;
```

每帧更新顺序固定为：主流程 → 并行根（优先级升序）→ Overlay。真正切换主流程时，退出顺序固定为：Overlay → 并行根（优先级降序）→ 旧主流程。

### 2.2 扩展流程类型
针对不同业务场景，框架预设了以下扩展：
- **SceneProcedureBase**：专为需要加载 XScene 的主流程设计。
  - `XScenePath`：重写以指定 XScene 资源路径。
  - 内部通过 `XSceneManager.LoadSceneAsync()` 加载；相同 XScene 已加载时直接完成准备，不重载 Unity 场景。
  - 加载成功后调用 `OnXSceneLoaded()`；加载失败时记录错误且不触发 `onReady` 或完成钩子。
  - 异步完成时只有该实例仍是当前主流程，才会继续激活 Module、UI 并调用完成钩子。
- **ParallelProcedureBase**：并行根流程基类，必须声明 `[ParallelProcedurePriority]`。
- **SubProcedureBase**：子流程基类。
  - 通过 `Parent` 属性（`SubProcedureBase<T>`）可安全访问所属的大流程实例。

### 2.3 驱动机制 (Automatic Drivers)
流程通过特性自动驱动其他系统，实现配置化、声明式的逻辑切换：
1. **模块驱动 (`[ProcedureModule]`)**：所有活跃分支的有效模块声明取并集（见 5.5 节）。
2. **UI 驱动 (`[ProcedureUI]`)**：按主流程、并行根优先级升序、Overlay 的顺序合成；`Replace` 清空低优先级面板，`Additive` 追加面板。
3. **相机驱动 (`[ProcedureCamera]`)**：声明流程所需的相机名称。进入阶段时，框架将通过 `UObjectFinder` 查找并激活该相机，并自动关闭前一个相机的激活状态。
   - **优先级规则**：每个分支内部优先采用子流程声明，否则采用根流程声明；分支之间由最高优先级的有效声明获胜，Overlay 拥有最终覆盖权。
   - **核心依赖**：依赖场景中需要切换的相机对象挂载 `UObjectReference`。
4. **鼠标与时间缩放 (`[CursorState]`、`[ProcedureTimeScale]`)**：`[CursorState]` 同时声明可见性与锁定模式，流程与面板都可使用；流程与相机采用相同的最高有效优先级规则，全部声明消失后恢复默认状态。

### 2.4 完整流程编写示例 (Usage Example)
以下是一个典型的游戏流程代码示例，展示了如何结合特性与生命周期钩子：

```csharp
using XFramework;

// 1. 定义流程依赖：自动加载模块、打开 UI、激活相机
[ProcedureModule(typeof(BattleModule))]
[ProcedureUI("BattlePanel")]
[ProcedureCamera("MainCamera")]
public class BattleProcedure : SceneProcedureBase
{
    // 指定该流程关联的 XScene 资源路径
    public override string XScenePath => "Assets/ABRes/XScene/MainBattle.asset";

    // XScene 就绪，且流程声明的 Module/UI 已完成刷新后调用
    public override void OnXSceneLoaded()
    {
        base.OnXSceneLoaded();
        BattleModule.Instance.StartBattle();
    }

    public override void OnUpdate()
    {
        base.OnUpdate();
        // 监测战斗是否结束
        if (BattleModule.Instance.IsBattleEnd)
        {
            // 2. 切换流程：跳转至大厅
            ProcedureManager.Instance.ChangeProcedure<LobbyProcedure>();
        }
    }
}

[ParallelProcedurePriority(100)]
[ProcedureUI(ProcedureAttributeMode.Additive, "TavernPanel")]
public class TavernProcedure : ParallelProcedureBase
{
}
```

---

## 3. 核心系统模块 (Core Modules)

### 3.1 资源管理 (ResourceManager)
XFramework 提供了一套高度抽象、接口统一且支持引用计数的资源管理系统。它在底层抹平了 **Resources**、**AssetDatabase (Editor)** 和 **AssetBundle** 的差异，并内置了高效的 **对象池 (Object Pooling)** 机制。

#### 1. 核心架构与加载策略
系统通过 `IResourceLoadHelper` 接口实现不同的加载后端。开发者无需关心当前是单机包还是热更包：
- **Editor 环境**：默认使用 `AssetDataBaseLoadHelper` 模拟加载，无需打 AB 包即可快速迭代。
- **Runtime 环境**：自动切换至 `AssetBundleLoadHelper`，支持依赖项自动分析与加载。
- **特定需求**：如果需要从 Unity 原生 `Resources` 文件夹加载，可使用带 `InResources` 后缀的方法，正常情况下不建议使用。

#### 2. 基础资源加载 (Assets)
加载贴图、材质、配置等非 GameObject 资源：
```csharp
// 1. 同步加载
Texture2D tex = ResourceManager.Instance.Load<Texture2D>("Assets/Art/Icon_01.png");

// 2. 异步加载 (支持 await)
AudioClip clip = await ResourceManager.Instance.LoadAsync<AudioClip>("BGM_Login");

// 3. 异步加载 (回调模式)
ResourceManager.Instance.LoadAsync<TextAsset>("GameConfig", (success, asset) => {
    if(success) Debug.Log(asset.text);
});
```

#### 3. 实例化与对象池 (Instantiation & Pooling)
针对 `GameObject`，框架提供了自动化的引用计数与池化管理。

**A. 普通实例化 (No Pool)**
仅利用路径管理功，生命周期由用户完全控制：
```csharp
var go = ResourceManager.Instance.Instantiate<GameObject>("Hero_Player");
// ... 逻辑处理 ...
ResourceManager.Instance.Release(go); // 统一使用 Release 接口
```

**B. 对象池实例化 (By Pool) —— 推荐**
内置 LRU (Least Recently Used) 清理机制，适合高频产生的子弹、特效等：
```csharp
// 从池中获取或异步加载并创建
var bullet = await ResourceManager.Instance.InstantiateAsyncByPool<GameObject>("Wfx_Bullet_01");

// 释放回池
ResourceManager.Instance.Release(bullet); 
```
> [!NOTE]
> **自动清理机制**：池中空闲对象默认在 60 秒后自动销毁并释放底层 AB 引用，无需担心内存内存溢出。

#### 4. 资源释放原则
**统一原则：所有通过 `ResourceManager` 加载或实例化的对象，必须通过 `ResourceManager.Instance.Release(obj)` 释放。**
- 如果是池化对象，它会回收到池中。
- 如果是普通对象，它会被销毁或解除对 AssetBundle 的引用计数。
- 当 AssetBundle 的引用计数归零时，框架会自动调用 `Unload(true)`。

#### 5. 手动添加资源
对于运行时创建或不经过资源后端的对象，可以使用 `AddResource(string key, Object resource)` 登记；类型为 `UnityEngine.Object`，可登记任意资源对象。`Load<T>`、`LoadAsync<T>`、`PrepareAsset`、`IsAssetExist` 以及实例化接口都会先按 key 查找手动资源，并按请求类型 `T` 匹配，手动资源优先于正常资源加载。
```csharp
ResourceManager.Instance.AddResource("ui-tip-entity", root);
TipLogicEntity tip = EntityManager.Instance.Allocate<TipLogicEntity>("ui-tip-entity");

EntityManager.Instance.RecycleAll<TipLogicEntity>();
ResourceManager.Instance.RemoveResource("ui-tip-entity");
```
- `RemoveResource` 只解除映射，不销毁登记的对象，也不影响已有实例。
- 每次登记使用独立的池分组，移除或重新登记后不会复用旧登记产生的池化实例。
- 手动资源生成的实例在释放和池过期时不会调用底层加载器的释放逻辑。

### 3.2 实体与对象池 (EntityManager)
为角色、怪物、子弹等提供配对的逻辑实体、`GameObject` View 分配、回收与池化管理。外部只能通过 `Allocate` 创建完整实体，Logic 与 View 作为一个整体管理生命周期。

- **分配和回收**：
  ```csharp
  EnemyLogicEntity enemy = EntityManager.Instance.Allocate<EnemyLogicEntity>(prefabPath, entityData);
  EntityViewComponent view = enemy.View;
  EntityManager.Instance.Recycle(enemy);

  // 不传 resourceKey：仅创建纯逻辑实体，不实例化视图、不挂载 EntityViewComponent
  PureLogicEntity pure = EntityManager.Instance.Allocate<PureLogicEntity>();
  ```
  传入 `resourceKey` 时，`Allocate` 创建并注册 Logic，从 `ResourceManager` 池实例化对应 `GameObject`，自动挂载 `EntityViewComponent`，再依次调用 `OnViewAttach()`、`OnAllocate()`；不传 `resourceKey` 时只创建 Logic 并调用 `OnAllocate()`，`View` 为 `null`。非泛型重载中 `Type logicType` 为第一个参数，`resourceKey` 为第二个参数；无 `resourceKey` 的纯逻辑重载只接收 `data` 和 `alias`。任一步骤失败都会销毁刚创建的 Logic。
- **Logic/View 职责**：代码中不再保留 `Entity` 组件或具体 Entity 子类；业务数据、状态和逻辑全部放在各自的 `LogicEntity` 子类中。视图由 `EntityViewComponent : LogicEntityComponent` 表示，持有池化 `GameObject` 和 `Transform`，提供组件查询、激活控制和通过 `MonoEvent` 执行的协程；逻辑通过 `View.GameObject / View.Transform / View.GetComponent / View.StartCoroutine` 等访问视图。`LogicEntity<TData>` 可提供强类型的 `Data`。生命周期钩子为 `OnCreate / OnViewAttach / OnViewDetach / OnAllocate / OnUpdate / OnRecycle / OnRelease / OnDestroy`，其中 `OnViewAttach / OnViewDetach` 在 `EntityViewComponent` 挂载/卸载时调用；AOI 等场景下同一 Logic 可能多次创建和回收视图，因此这两个钩子可能触发多次，`OnAllocate / OnRecycle / OnRelease` 两种实体都会调用。
- **Prefab 视图约束**：Prefab 根节点不再需要挂载任何脚本组件；具体运行时逻辑由 `Allocate` 传入的 `LogicEntity` 类型决定。视图场景反查（如碰撞体命中归属哪个 Logic）由 `EntityManager` 维护的 `GameObject -> LogicEntity` 映射完成，可通过 `GetLogicEntityInParent(Component)` 获取。
- **逻辑组件**：`LogicEntity` 可按具体类型挂载 `LogicEntityComponent`，同一类型只能有一个实例，组件实例移除后不能复用。
  ```csharp
  public sealed class MoveComponent : LogicEntityComponent
  {
      private readonly float m_Speed;
      public MoveComponent(float speed) { m_Speed = speed; }

      protected override void OnUpdate() { /* 使用 m_Speed 与 Owner.Data */ }
  }

  MoveComponent move = logic.AddComponent(new MoveComponent(3f));
  move.IsEnabled = false;
  move.IsEnabled = true;
  logic.RemoveComponent(move);
  ```
  挂载后依次执行 `OnInitialize`、`OnEnable`，之后启用期间更新；禁用只停止更新，恢复不会重复初始化。移除时执行 `OnDisable`（若启用）和 `OnDestroy`。构造参数保存组件私有配置，实体共享输入读取 `Owner.Data`。组件在 `EntityViewComponent` 挂载/卸载时会收到 `OnViewAttach / OnViewDetach`，用于初始化或清理依赖视图的逻辑；在视图已挂载后新增的组件会立即收到一次 `OnViewAttach`。组件可能在 View 挂载前初始化，`OnInitialize`、`OnEnable` 不得依赖 `View`；依赖 View 的逻辑放在 `OnViewAttach` 或 `LogicEntity.OnAllocate`。组件更新与清理由 `EntityManager` 独立驱动，派生类覆写 `OnCreate/OnUpdate/OnDestroy` 时不需要调用 `base`。
- **职责边界**：`EntityManager` 不维护 Entity 之间的逻辑父子关系。GameObject 的表现层级直接使用 `Transform` 或业务挂点系统；需要独立于模型存在的逻辑实体关系，应由游戏逻辑层的数据系统维护。

### 3.3 UI 界面系统 (UIManager)
基于自动化特性的纯 C# 界面管理。
- **配置面板**：
  ```csharp
  [PanelInfo("InventoryPanel", "Assets/UI/Inventory.prefab", PanelLevel.Medium)]
  public class InventoryPanel : PanelBase { ... }
  ```
- **控制界面**：
  ```csharp
  UIManager.Instance.OpenPanel("InventoryPanel", initData);
  UIManager.Instance.ClosePanel("InventoryPanel");
  ```
- **核心约定**：
  - 面板继承 `PanelBase`，并使用 `[PanelInfo]` 声明面板名、Prefab 路径和层级。
  - 通过 `UIManager.Instance.OpenPanel(...)` / `ClosePanel(...)` 控制界面显隐。
  - 面板内通过 `Find<T>("NodeName")` 或 `this["NodeName"]` 查找挂有 `XUIBase` 派生组件的节点。
  - 具体系统说明、面板写法、节点绑定、Prefab 结构和直接生成要求见 [UI 系统详细说明](./Doc/UI.md)。

### 3.4 消息广播系统 (MessageManager)
基于字符串事件名的全局消息中心，实现模块间的极致解耦。框架极度推崇使用 **"自动化特性绑定"** 以替代繁琐的手动注册。

#### 1. 自动化绑定机制 (EventListener)
通过在方法上添加 `[EventListener]` 特性，框架会利用 `EventRegisterHelper` 自动识别并绑定对应的事件。

**推荐写法示例：**
```csharp
// 监听"玩家死亡"消息，支持最多 3 个泛型参数
[EventListener("OnPlayerDead")]
private void HandlePlayerDead(string playerName, int score)
{
    Debug.Log($"{playerName} was dead. Final score: {score}");
}
```

#### 2. 底层原理与生命周期管理
`EventRegisterHelper` 会在内部扫描目标类的所有方法，并将其包装为高效的 `Delegate`。
- **框架基类支持**：
  - `PanelBase`：在 `OnBeforeOpen` 时注册，`OnBeforeClose` 时注销。
  - `ProcedureBase` / `SubProcedureBase`：进入流程时注册，离开时注销。
  - `GameModuleWithEvent`：模块初始化时注册，销毁时注销。
- **如果你在普通类中使用**：
  需手动持有 `EventRegisterHelper` 实例，在合适时机调用 `Register()` 和 `UnRegister()`。

#### 3. 手动模式 (极少场景)
虽然不推荐，但在需要极致动态控制监听的场景下可以手动调用：
```csharp
// 注册
MessageManager.Instance.AddListener("OnUpdate", MyCallback);
// 注销
MessageManager.Instance.RemoveListener("OnUpdate", MyCallback);
// 广播
MessageManager.Instance.BroadCast("OnUpdate", arg1, arg2);
```

> [!IMPORTANT]
> **开发指南**：流程和子流程可直接在基类中使用 `[EventListener]`，无需选择额外的 `WithEvent` 基类。其他系统仍按各自生命周期类型管理事件绑定。

### 3.5 异步与并发处理 (XTask)

### 3.6 有限状态机 (FSM)

XFramework 现已提供一套全新的现代 FSM 底座，核心类型位于 `Runtime/Modules/FSM/`，统一命名空间为 `XFramework.Fsm`。

#### 1. 设计目标
- **纯 C# 核心**：`Fsm<TContext>` 与 `FsmState<TContext>` 不直接依赖 Unity API，适合角色 AI、流程驱动和工具态逻辑复用。
- **强类型上下文**：长期状态数据统一放在 `TContext` 中，状态切换只携带一次性 `payload`。
- **统一托管模式**：
  - **Global FSM**：由 `FsmManager` 创建并自动 `Update()`，适合全局工具态、输入模式、运行时流程控制。
  - **Instance FSM**：由 `FsmManager` 创建并托管，适合挂靠到具体业务对象并进入调试中心。

#### 2. 核心 API
```csharp
using XFramework.Fsm;

public sealed class ActorContext
{
    public string Name;
}

public sealed class IdleState : FsmState<ActorContext>
{
    public override void OnEnter(FsmTransition transition)
    {
        // 进入状态
    }
}

// Instance FSM：由 FsmManager 创建并托管
var actorFsm = FsmManager.Instance.CreateInstanceFsm("Npc_A_Fsm", new ActorContext
{
    Name = "Npc_A"
}, owner);

actorFsm.AddState<IdleState>();
actorFsm.Start<IdleState>();
```

`Fsm<TContext>` 固定提供以下能力：
- `AddState<TState>()` / `AddState(FsmState<TContext>)`
- `Start<TState>(object payload = null)`
- `ChangeState<TState>(object payload = null)`
- `Stop(object payload = null)`
- `Update()`
- `Dispose()`
- 调试事件：`StateChanging`、`StateChanged`、`StateStopped`
- 重入规则：若在 `StateChanging`、`OnExit`、`OnEnter`、`StateChanged` 中再次请求切换，FSM 不会立即嵌套执行，而是在当前切换完成后串行处理最后一次待处理请求。

#### 3. Runtime 管理器
`FsmManager` 同时承担**全局 FSM 驱动**与**调试注册中心**两项职责：

```csharp
using XFramework.Fsm;

var globalFsm = FsmManager.Instance.CreateGlobalFsm("MapEdit", new ActorContext());
globalFsm.AddState<IdleState>();
globalFsm.Start<IdleState>();
```

```csharp
using XFramework.Fsm;

// Instance FSM：由 FsmManager 驱动，同时出现在调试器中
var actorFsm = FsmManager.Instance.CreateInstanceFsm("Npc_A_Fsm", new ActorContext
{
    Name = "Npc_A"
}, owner);

actorFsm.AddState<IdleState>();
actorFsm.Start<IdleState>();
```

- `CreateGlobalFsm<TContext>(string key, TContext context, bool autoStart = false)`
  - 当 `autoStart = true` 时，首个注册进来的状态会自动作为初始状态启动。
- `CreateInstanceFsm<TContext>(string key, TContext context, UnityEngine.Object owner = null, bool autoStart = false)`
  - 创建挂靠到业务对象的实例 FSM，并自动加入 `FsmDebugger` 与运行时驱动列表。
- `GetGlobalFsm(string key)` / `TryGetGlobalFsm(string key, out IFsmInspectable fsm)`
- `Unregister(string key)`

#### 3.1 驱动规则
- `CreateGlobalFsm` 创建的 FSM 会自动被 `FsmManager.Update()` 驱动。
- `CreateInstanceFsm` 创建的 FSM 会自动被 `FsmManager.Update()` 驱动，并进入调试中心。
- 业务侧不再直接 `new Fsm<TContext>(...)`；运行时 FSM 统一由 `FsmManager` 创建。
- `Unregister` 仅取消托管与调试注册，不会自动 `Dispose()` 该 FSM；实例生命周期仍由业务方负责。

#### 4. 调试与观察
- 菜单 **`XFramework/Debug/FSM Debuger`**：查看当前所有 Global / Instance FSM 的 key、scope、context、当前状态、上一次切换与 payload 摘要。
- 控制台命令 **`fsm_list`**：通过 `XCommand` 输出当前所有活动 FSM 的文本快照。

#### 5. 迁移说明
- 旧实现已整体迁移到 `XFramework.FsmOld` 命名空间，仅作为过渡保留。
- `FsmOld` / `FsmManagerOld` / `FsmStateOld` 不再扩展新能力。
- 若需要子状态，请在状态内部再组合一个新的 `Fsm<TSubContext>`，不要继续依赖旧的 `TowLevel` 风格设计。

### 3.7 数据表驱动配置 (`XDataTable`)

`XDataTable` 用于加载 `.xasset` 配表文本资源，并按数据类型缓存表数据。业务表通常继承 `XDataTable<TData>`、`XDataTableHasKey<TKey, TData>` 或 `XDataTableHasAlias<TKey, TData>`，再通过 `[DataResourcePath]` 与 `[TargetDataType]` 绑定资源路径和数据结构。

- 核心源码目录：[`Runtime/Modules/Data/`](./Runtime/Modules/Data/)
- 完整专题文档：[`Doc/XDataTable.md`](./Doc/XDataTable.md)

适合用于统一维护配表资源绑定、主键/别名访问、首次加载后的索引构建，以及各类业务表的缓存使用约定。详细的基类职责、`AfterLoad()` 示例和访问方式，请直接阅读专题文档。

---

## 4. 实用工具合集 (Utility & Tools)

### 4.1 通用底层 `Utility`

> [!TIP]
> **API 速查手册**：为了方便开发，我整理了一份详尽的 [API 速查手册 (Doc/API_QUICK_REFERENCE.md)](./Doc/API_QUICK_REFERENCE.md)，涵盖了 80% 的日常常用方法。

纯 C# 底层通用算法集合，不依赖 Unity 引擎，可在任何 .NET 环境中使用。

| 类名                 | 功能领域         | 源码链接                                              |
| :------------------- | :--------------- | :---------------------------------------------------- |
| **`Utility.Json`**   | 跨平台 Json 包装 | [Utility.Json.cs](./Core/Utility/Utility.Json.cs)     |
| **`Utility.Random`** | 随机算法集       | [Utility.Random.cs](./Core/Utility/Utility.Random.cs) |
| **`Utility.Text`**   | 字符串与正则强化 | [Utility.Text.cs](./Core/Utility/Utility.Text.cs)     |
| **`Utility.Time`**   | 时间戳与格式化   | [Utility.Time.cs](./Core/Utility/Utility.Time.cs)     |
| **`Utility.Enum`**   | 枚举扩展         | [Utility.Enum.cs](./Core/Utility/Utility.Enum.cs)     |
| **`Utility.List`**   | 集合增强         | [Utility.List.cs](./Core/Utility/Utility.List.cs)     |
| **`Extend.CSharp`**  | 原生类型语法糖   | [Extend.CSharp.cs](./Core/Utility/Extend.CSharp.cs)   |

### 4.2 引擎特定高级工具 `UUtility`
专为 Unity 引擎设计的工具合集。

| 类名                   | 功能领域                | 源码链接                                                           |
| :--------------------- | :---------------------- | :----------------------------------------------------------------- |
| **`UUtility`**         | 引擎工具总入口          | [UUtility.cs](./Runtime/Tools/Utility/UUtility.cs)                 |
| **`UUtility.Model`**   | **[强大]** 动态网格构建 | [UUtility.Model.cs](./Runtime/Tools/Utility/UUtility.Model.cs)     |
| **`UUtility.Bezier`**  | 贝塞尔曲线算法          | [UUtility.Bezier.cs](./Runtime/Tools/Utility/UUtility.Bezier.cs)   |
| **`UUtility.Physics`** | 物理检测强化            | [UUtility.Physics.cs](./Runtime/Tools/Utility/UUtility.Physics.cs) |
| **`UUtility.UI`**      | 原生 UI 控制增强        | [UUtility.UI.cs](./Runtime/Tools/Utility/UUtility.UI.cs)           |
| **`UUtility.Grid`**    | 格子/相交判定           | [UUtility.Grid.cs](./Runtime/Tools/Utility/UUtility.Grid.cs)       |
| **`UUtility.Log`**     | 运行时彩色日志          | [UUtility.Log.cs](./Runtime/Tools/Utility/UUtility.Log.cs)         |
| **`UUtility.Gizmos`**  | 调试绘图扩展            | [UUtility.Gizmos.cs](./Runtime/Tools/Utility/UUtility.Gizmos.cs)   |
| **`UUtility.Prefs`**   | 安全偏好设置            | [UUtility.Prefs.cs](./Runtime/Tools/Utility/UUtility.Prefs.cs)     |
| **`UUtility.Vector`**  | 向量高频计算            | [UUtility.Vector.cs](./Runtime/Tools/Utility/UUtility.Vector.cs)   |
| **`Extend.Unity`**     | Unity 组件语法糖        | [Extend.Unity.cs](./Runtime/Tools/Utility/Extend.Unity.cs)         |

### 4.3 场景极速查询 (`UObjectFinder`)
拒绝传统的 `GameObject.Find`，依靠强引用查找体系和类型约束安全提取组件。该系统分为两部分：**挂载注册**与**高速查询**。

#### 1. 如何挂载组件 (UObjectReference)
若要使某个对象及其组件能被查找，必须在该 GameObject 上挂载 **`UObjectReference`** 组件：
- **注册模式 (`RegistrationMode`)**：
  - `Single`：默认单值模式。对象注册到单值字典，可通过 `Find` / `Find<T>` 查询。
  - `List`：列表模式。对象注册到列表字典，可通过 `FindList` / `FindList<T>` 查询；该模式下会强制使用自定义 Key。
- **默认路径**：在 `Single` 模式下，不勾选 `Use Key` 时，查询路径 (Path) 即为该 **GameObject 的名称**。
- **自定义路径**：在 `Single` 模式勾选 `Use Key`，或切换到 `List` 模式后填写 Key。查询路径即为 **`Key` 本身**。
- **自动补值**：当对象进入需要使用 Key 的状态（勾选 `Use Key` 或切换为 `List` 模式）且当前 Key 为空时，框架会自动将其填充为 `gameObject.name`。
- **生命周期**：组件在 `Awake` 时自动向 `UObjectFinder` 注册，在 `OnDestroy` 时自动注销，确保引用安全且无残留。

#### 2. 高速查询示例 (Query)
```csharp
// 1. Single 模式：获取 GameObject 引用
GameObject cameraGo = UObjectFinder.Find("MainCamera");

// 2. Single 模式：直接获取并提取指定组件 (推荐)
var menu = UObjectFinder.Find<TavernMenu>("Menu");

// 3. List 模式：获取同一个 key 下的全部 GameObject
IReadOnlyList<GameObject> orderPoints = UObjectFinder.FindList("OrderPoints");

// 4. List 模式：直接提取同一个 key 下的全部目标组件
IReadOnlyList<Transform> spawnPoints = UObjectFinder.FindList<Transform>("NpcSpawns");
```

#### 3. 查询规则与行为说明
- `Find` / `Find<T>` 只查询 `Single` 模式对象；`List` 模式对象不会被这两个接口命中。
- `FindList` / `FindList<T>` 只查询 `List` 模式对象；返回结果按 **场景加载顺序 + Hierarchy 顺序** 稳定排序。
- `FindList<T>` 会自动跳过未挂载目标组件的条目。
- `Single` 模式下同 key 重复注册时，后注册的对象会覆盖前一个并输出警告。
- `List` 模式下允许多个对象共享同一个 key，它们会全部归入同一个列表结果。

#### 4. 编辑器辅助工具
- 可通过菜单 **`XFramework/Debug/UObjectFinderDebugger`** 打开可视化窗口，浏览当前已加载场景中的全部 `UObjectReference`。
- 窗口支持搜索、定位、Key/注册模式筛选，以及 `List` 组的展开与收起，适合排查 key 配置与列表归组情况。

> [!TIP]
> **设计初衷**：旨在解决 `GameObject.Find` 性能低下的问题。通过 `UObjectReference` 建立的强引用字典查询，效率接近 $O(1)$，特别适合跨模块访问关键节点（如 MainCamera、UIRoot）或动态生成的实体。

### 4.4 C# 原生高效序列化 (`Serialize`)
通过 `unsafe` 关键字突破性能瓶颈的 `UBinaryReader/UBinaryWriter`。在海量网络包传输及存档加解密上，带来越级性能提升。

### 4.5 XCommand 运行时控制台

一套命令注册与执行链路，同时服务**游戏内 UGUI 控制台、编辑器窗口、C# API、外部 CLI、远程 Hunter** 五种入口。

- **游戏内控制台**：在 `XGame` 左下角「调试」按钮切换 `XCommand.IsOpen` 拉起（首次打开才初始化）。内置实时日志着色、执行器下拉、历史加载与异常详情开关。
- **编辑器窗口**：菜单 **`XFramework/Debug/XCommand`**，包含终端、命令手册（搜索 / 模式与分类筛选 / 收藏 / 诊断）以及 CLI Server 状态菜单。
- **命令声明**：继承 `XCommandGroup` 的类中，静态方法标记 `[XCommandEntry]` 即可被自动扫描；泛型或参数不合法的方法只会产生诊断，不会注册。
- **内置能力**：GameObject 与 UGUI 查询、`ui-act` 点击注入、`wait-for` 条件等待、`logs` 日志查询、`screenshot` 截图、`scene-state` / `app-state` 状态快照，以及异步 operation 的查询与取消。
- **对外 CLI**：Editor 与 Development Player 会自动启动 loopback 服务，可用 `xcli.ps1 exec '<命令>'` 从外部进程驱动 Unity，支持 operation 等待、超时与确认机制。
- **编辑器命令**：`recompile`（触发脚本编译）、`play-start`（进入 Play Mode）、`preview-prefab`（离屏渲染 Prefab 导出 PNG）、`font_bake`（补齐 TMP 字体缺字）。
- **其他模块贡献的命令**：`fsm_list`（FSM 快照）、`procedure-switch`（切换主流程）、`ui-open` / `ui-close`（按面板名开关 UI）。

完整的命令清单、特性字段、CLI 协议与自动化管道说明见 [XCommand 模块文档](./Modules/XCommand/README.md)。

### 4.6 XInspector 数据检查面板

`XInspector` 是基于 UI Toolkit 的数据检查与编辑面板，核心代码位于 `Modules/XInspector/`。它和 Unity 默认 Inspector 共享同一套 `PropertyAttribute` 语义：常规 `MonoBehaviour` 字段由 `PropertyDrawer` 绘制；`XInspector` 绑定普通对象、节点数据或工具态数据时，会扫描带 `[CustomPropertyDrawer(typeof(SomeAttribute))]` 的 `XInspectorElement`，把已接入的 Attribute 映射到 UI Toolkit 绘制器。

这意味着业务侧优先只写字段标记；默认 Inspector 和 `XMonoBehaviourInspector` 走 Unity `PropertyDrawer`，嵌入式 `XInspector` 走对应的 `XInspectorElement` 桥接绘制器。

#### 1. 核心绑定规则
- `new XInspector().Bind(obj)` 绑定引用类型对象；值类型需要先包一层 `StructContainer`，不能直接绑定。
- 公开字段和公开可读写属性会自动显示；非公开字段/属性只有添加 `[ElementProperty]` 后才会显示。
- `[InspectorName("显示名")]` 是显示名来源；未配置时会把字段名简单格式化，例如 `m_value` 显示为 `Value`。
- `[HideInInspector]` 可隐藏字段；自动属性需要写成 `[field: HideInInspector]`，让标记落到 backing field 上。
- `[ElementProperty("成员名")]` 用于指定成员名或让属性进入 `XInspector`，不是推荐的显示名方案。
- `List<T>` 和一维数组上的 `PropertyAttribute` 会作用到集合元素绘制器，例如 `[TextArea]`、`[DataTableRef(...)]`。

```csharp
using UnityEngine;
using XFramework;

public sealed class ExampleNode
{
    [InspectorName("剧情 Id")]
    [DataTableRef(typeof(StoryGraphDataTable))]
    public int storyGraphId;

    [TextArea]
    public string[] choices;

    [HideInInspector]
    public string debugKey;
}
```

#### 2. 内置类型绘制器
`XInspectorElement` 通过 `[DefaultSportTypes]` 和 `[SupportHelper]` 自动注册，不需要手动配置：

| 类型/场景 | 绘制器能力 |
| :-------- | :--------- |
| `bool` | 开关字段 |
| `string` | 文本字段；带 `[TextArea]` 时使用多行文本 |
| 整数类型 | `int`、`uint`、`long`、`ulong`、`byte`、`sbyte`、`short`、`ushort`、`char` |
| 小数类型 | `float`、`double`、`decimal` |
| `enum` | 普通枚举下拉；`[Flags]` 枚举使用 flags 绘制器 |
| 数组/`List<T>` | 可折叠列表，元素根据元素类型或字段上的 Attribute 继续选择绘制器 |
| 普通对象 | 可折叠对象，递归显示其公开字段和标记属性 |

#### 3. PropertyAttribute 与 PropertyDrawer
通用属性位于 `Runtime/Tools/CustomeInspector/PropertyAttributes/`，默认 Inspector 的绘制器位于 `Editor/Tools/CustomeInspector/InspectorDrawers/`。这些 Attribute 可直接用于普通 `MonoBehaviour` 和 `XMonoBehaviour`；其中提供了 `XInspectorElement` 桥接的 Attribute，也可用于可被 `XInspector` 绑定的数据对象。

| Attribute | 作用 |
| :-------- | :--- |
| `[ReadOnly]` | 字段只读显示 |
| `[Display(nameof(Method))]` | 根据无参 `bool` 方法控制字段是否显示 |
| `[Enable(nameof(Method))]` | 根据无参 `bool` 方法控制字段是否可编辑 |
| `[TextDropdown(nameof(Method))]` | `string` 字段下拉；方法返回 `string` 或 `IEnumerable<string>` |
| `[FilePath("txt")]` / `[FolderPath]` / `[AssetFolderPath]` | `string` 路径选择 |
| `[AssetPath(typeof(TextAsset))]` | 用资源对象选择器编辑资源路径字符串 |
| `[DataTableRef(typeof(TableType))]` | 数据表引用选择与定位；在 XInspector 中由 `DataTableRefElement` 提供选择窗口 |
| `[UIClickSound]` | 从 `XFrameworkSetting` 中选择 UI 点击音效 key，并可定位配置 |
| `[Layer]` | 将 `int` 或 `string` 字段绘制为 Unity Layer 选择器 |
| `[Password]` | 密码文本输入 |
| `[Hyperlink("标题")]` | 链接字段 |
| `[Color(r, g, b, a)]` | 带颜色提示的字段 |
| `[PrettyBox]` / `[PrettyList]` | 更紧凑地显示结构体或列表数据 |
| `[PolymorphicList]` | 让 `List<T>` / `T[]` 使用运行时类型绘制元素；可传入具体类型白名单 |
| `[ShowAsFlags]` | 把枚举按位掩码方式显示 |
| `[ShowInBin32]` / `[ShowInHex(places)]` | 数值的二进制/十六进制辅助显示 |
| `[ShowInRow(...)]` | 将结构体指定字段横向排布 |

当前已接入 `XInspectorElement` 桥接的 Attribute 包括：
- Unity 原生 `[TextArea]`：`string` 字段/集合元素多行文本。
- `[AssetPath(typeof(TAsset))]`：资源路径字符串用 `ObjectField` 编辑；当前资源为 `Texture`、`Texture2D` 或 `Sprite` 时显示折叠箭头，并默认展开字段下方的图片预览。
- `[DataTableRef(typeof(TableType))]`：数据表引用显示、定位、双击打开和选择窗口。
- `[PolymorphicList(typeof(A), typeof(B))]`：集合元素按运行时类型绘制；传参时使用白名单，不传参时扫描声明元素类型的可创建子类。新增/插入时通过表头类型下拉选择具体类型，已有元素只在 `Element N` 后显示类型简称，不提供类型切换。

```csharp
using System.Collections.Generic;
using UnityEngine;
using XFramework;

public sealed class InspectorExample : XMonoBehaviour
{
    [ReadOnly]
    public int id = 1001;

    [TextDropdown(nameof(GetNames))]
    public string selectedName;

    [AssetPath(typeof(TextAsset))]
    public string configPath;

    public bool showAdvanced;

    [Display(nameof(ShouldShowAdvanced))]
    public string advancedValue;

    private bool ShouldShowAdvanced()
    {
        return showAdvanced;
    }

    private static IEnumerable<string> GetNames()
    {
        return new[] { "Alpha", "Beta", "Gamma" };
    }
}
```

```csharp
using System;
using System.Collections.Generic;
using XFramework;

public sealed class DialogueGraph
{
    [PolymorphicList(typeof(DialogueTextNode), typeof(DialogueChoiceNode))]
    public List<DialogueNode> nodes = new();
}

[Serializable]
public abstract class DialogueNode
{
    public string id;
}

[Serializable]
public sealed class DialogueTextNode : DialogueNode
{
    public string text;
}

[Serializable]
public sealed class DialogueChoiceNode : DialogueNode
{
    public string[] choices;
}
```

#### 4. XMonoBehaviourInspector 额外能力
继承 `XMonoBehaviour` 的组件会使用 `XMonoBehaviourInspector`。它保留 Unity 默认 Inspector 和全部 `PropertyDrawer` 行为，并额外提供三类编辑器增强：

- **非序列化字段显示**：字段添加 `[ShowInInspector]` 后，即使未被 Unity 序列化也会显示；使用 XInspector 的类型绘制器并实时刷新，可叠加 `[ReadOnly]` 禁止编辑。已经由 Unity 默认显示的序列化字段不会重复绘制。
- **方法按钮**：无参方法添加 `[Button]` 后，会在 Inspector 底部生成按钮；支持多选对象、Undo、场景 dirty 标记，以及按 `Order` 排序。
- **Scene 视图句柄**：字段添加 `SceneHandlerAttribute` 派生标记后，会在 `OnSceneGUI` 中绘制和编辑对应场景句柄。

`[ShowInInspector]` 不会改变 Unity 序列化规则；非序列化字段的修改只作用于当前对象实例，不会保存到场景或 Prefab。多对象选择时，这类字段只读显示第一个对象的当前值。

`[Button]` 支持 `EnableMode.Always`、`EnableMode.Editor`、`EnableMode.Playmode` 三种启用模式：

```csharp
using UnityEngine;
using XFramework;

public sealed class SpawnArea : XMonoBehaviour
{
    [ShowInInspector, ReadOnly]
    private int runtimeSpawnCount;

    [MoveHandler("出生点")]
    public Vector3 spawnPoint;

    [RadiusHandler("警戒半径")]
    public float alertRadius = 3f;

    [Button("刷新缓存", ButtonAttribute.EnableMode.Editor, order: 10)]
    private void RefreshCache()
    {
        Debug.Log("Refresh editor cache");
    }
}
```

Scene 句柄当前内置：

| Attribute | 支持字段 | 行为 |
| :-------- | :------- | :--- |
| `[MoveHandler]` | `Vector3`、`Vector2` | 位置移动手柄 |
| `[RadiusHandler]` | `float`、`int` | 以组件 Transform 为中心编辑半径 |
| `[BoundsHandler]` | `Bounds` | 包围盒编辑手柄 |
| `[DirectionHandler]` | `Vector3`、`Vector2` | 方向辅助显示，可动态闪烁 |
| `[CircleAreaHandler]` | `float` | 按 X/Y/Z 轴显示圆形区域 |

#### 5. 扩展绘制器
扩展普通字段类型时，新增 `XInspectorElement` 子类并添加 `[DefaultSportTypes(typeof(MyType))]`；扩展复杂匹配规则时实现 `ISupport` 并添加 `[SupportHelper(typeof(MySupport))]`。

扩展一套可被 Unity 默认 Inspector 和 `XInspector` 共用的 Attribute 时：
1. 在 Runtime 定义继承 `PropertyAttribute` 的 Attribute。
2. 如果需要默认 Inspector 支持，编写 `PropertyDrawer`。
3. 如果需要 `XInspector` 支持，编写继承 `XInspectorElement` 的 UI Toolkit 绘制器，并同样标记 `[CustomPropertyDrawer(typeof(MyAttribute))]`。
4. 绘制器需要读取 Attribute 参数时，实现 `IPropertyAttributeElement.SetPropertyAttribute(PropertyAttribute attribute)`。

### 4.7 XAnimation 播放系统

`XAnimation` 是基于 Unity Playables 的轻量动画播放系统，核心代码位于 `XAnimation/Runtime/`，统一命名空间为 `XFramework.Animation`。它用 `.xanimation` / `.xanimationoverride` 文本配置描述动画通道、状态、动画片段、事件点和换装覆盖关系，运行时由 `XAnimationDriver` 驱动播放，并支持默认兼容的 `Manual` 模式和性能优先的 `GameTime` 模式。

- 核心源码目录：[`XAnimation/Runtime/`](./XAnimation/Runtime/)
- 完整专题文档：[`XAnimation/Doc/XAnimation.md`](./XAnimation/Doc/XAnimation.md)

适合用于代码显式控制动画状态、多通道混合、1D Blend、2D Directional Blend、Cue 事件分发以及 Override Asset 复用。XAnimation Cue 在 `Manual` 与 `GameTime` 下都由内部 `PlayableBehaviour` 跟随 `PlayableGraph` 采集，`Step` / `SyncFrame` 仍仅支持 `Manual`；Unity 原生 `AnimationEvent` 默认通过 `Animator.fireEvents = false` 关闭，但仍可从 `AnimationClip.events` 派生 XAnimation Cue；编辑器预览窗口始终固定 `Manual`，保证 Seek、单帧步进、Cue Log 和调试显示稳定。2D Blend 支持 `Blend2DSimpleDirectional` 与 `Blend2DFreeformDirectional`，后者可表达同方向 walk/run 这类方向 + 半径混合。详细的资源结构、运行时示例、播放接口、打断规则和 Root Motion 约定，请直接阅读专题文档。

### 4.8 类型别名与实例构造 (XType)

`XType` 是类型系统的唯一对外入口。普通 C# 类标记 `[XTypeAlias("别名")]` 后，即可用字符串查询类型并创建实例，无需在业务代码里散落 `Type.GetType`、程序集扫描与 `Activator.CreateInstance`。

```csharp
using XFramework.TypeSystem;

[XTypeAlias("task.condition.hasItem")]
public sealed class HasItemCondition : ITaskCondition { }

ITaskCondition condition = XType.Create<ITaskCondition>("task.condition.hasItem");
```

- 仅标记 `[XTypeAlias]` 的类会进入索引，别名全局唯一且区分大小写。
- 别名重复、空别名、抽象类或泛型类型定义会在构建索引时抛出 `XFrameworkException`。
- `XType.TryGet` / `XType.Get` 查询，`XType.GetAliases` 枚举，`XType.Refresh` 在动态加载程序集后重建索引。
- 仅支持普通 C# 类；IL2CPP 下需用 `[Preserve]` 或 `link.xml` 防止裁剪。

完整说明见 [类型系统文档](./Doc/TypeSystem.md)。

---

## 5. 自定义模块开发 (Custom Module Development)

遵循 XFramework 的设计模式，您可以轻松扩展自己的业务模块。

### 5.1 创建模块类
继承 `GameModuleBase<T>` 来创建一个新的模块。使用自引用泛型以自动支持单例访问。

```csharp
using XFramework;

// (可选) 标记生命周期，GameEntry.InitializeModules 时会自动根据类型加载
[ModuleLifecycle(ModuleLifecycle.Normal)]
public class MySystemModule : GameModuleBase<MySystemModule>
{
    public override void Initialize()
    {
        base.Initialize();
        // 此处编写初始化逻辑（如：加载本地缓存、订阅系统事件）
    }

    public void BusinessLogic()
    {
        // 编写您的业务功能
    }

    public override void Shutdown()
    {
        // 此处编写清理逻辑
        base.Shutdown();
    }
}
```

### 5.2 处理依赖关系
如果您的模块依赖于其他模块（例如 UIManager），请使用 `[DependenceModule]` 特性。框架会保证在初始化您的模块之前，先加载并初始化依赖项。

```csharp
[DependenceModule(typeof(UIManager))]
public class BattleModule : GameModuleBase<BattleModule> { ... }
```

### 5.3 需要轮询的模块 (MonoModule)
如果模块需要每帧 `Update`（由 GameEntry 驱动），请继承 `MonoGameModuleBase<T>`：

```csharp
public class TimerModule : MonoGameModuleBase<TimerModule>
{
    // 如果不重写，默认值为 GameModulePriority.Default (200)
    // 基础设施建议使用 GameModulePriority.Highest (0) 等较小数值
    public override int Priority => (int)GameModulePriority.Default; 

    public override void Update()
    {
        // 每帧执行的逻辑
    }
}
```

### 5.4 模块优先级 (Priority)
所有模块都可以重写 `Priority` 属性。
- **语义分层**：数值越小，地位越高（参考 `GameModulePriority`）。
- **Update 顺序**：`Priority` 数值越小，在链表中排得越靠前，每帧执行顺位也越靠前。
- **Shutdown 顺序**：在 `ClearAllModule` 时，依赖者先销毁、被依赖模块后销毁；没有依赖约束的模块再按 `Priority` 降序销毁。

### 5.5 注册与访问
- **显式手动加载**：`GameEntry.AddModule<MySystemModule>();`
- **单例访问**：`MySystemModule.Instance.BusinessLogic();`

> [!TIP]
> **自动事件绑定**：如果您的模块需要监听 `MessageManager` 事件，必须改用继承 `GameModuleWithEvent<T>`（如果还需要 `Update` 轮询则继承 `MonoGameModuleWithEvent<T>`）。它会自动利用反射扫描并绑定类中所有带有 `[EventListener]` 特性的方法（**支持 private 方法监听，保持良好的封装性**），并在 `Shutdown` 时自动解绑。为追求极致效率，默认的 `GameModuleBase` 是不具有反射注册功能的。

### 5.5 模块生命周期详解 (Module Lifecycle)

通过 `[ModuleLifecycle]` 特性，您可以精确控制模块的存续时间。

| 生命周期类型            | 行为说明                                                                                 |
| :---------------------- | :--------------------------------------------------------------------------------------- |
| **`Normal`**            | **默认模式**。需要手动通过 `GameEntry.AddModule` 创建，也可以手动 `Shutdown`。           |
| **`Persistent`**        | **静态持久化**。在框架初始化时加载，**不允许被手动卸载**。适合底层系统（如资源、日志）。 |
| **`RuntimePersistent`** | **运行期持久化**。仅在游戏运行时加载，直到游戏结束才销毁。                               |
| **`Procedure`**         | **流程绑定**。模块的生命周期与 `ProcedureBase` 挂钩。                                    |

#### 5.5.1 关于 Procedure 绑定的特殊说明
若模块标记为 `ModuleLifecycle.Procedure`，它将不再需要手动加载。您只需在对应的流程类上打标签：

```csharp
[ProcedureModule(typeof(MySystemModule))]
public class BattleProcedure : SceneProcedureBase { ... }
```
- **进流程时**：`ProcedureManager` 发现 `BattleProcedure` 需要该模块，若未加载则自动 `AddModule`。
- **出流程时**：如果下一个流程不需要该模块，框架会自动调用 `Shutdown` 释放资源。

#### 5.5.2 模块销毁顺序 (Shutdown Order)
在调用 `GameEntry.ClearAllModule(force)` 时，系统会先按照 `[DependenceModule]` 生成销毁顺序，再用 `Priority` 处理没有依赖约束的模块。
- **依赖规则**：若 `ModuleA` 依赖 `ModuleB`，则 `ModuleA` 必须先执行 `Shutdown`，`ModuleB` 后执行。
- **优先级规则**：没有依赖约束的模块按照 `Priority` 降序销毁，数值大的模块先执行 `Shutdown`。
- **结果**：上层模块清理期间，其依赖的存档、资源等底层设施仍然可用。

---

## 6. 项目起步与新手指南 (Getting Started)

### 6.1 如何构建自己的第一个游戏：
1. **创建启动脚本**：新建一个 C# 脚本（通常命名为 `Game.cs`），继承自 `XFramework.XGame`。
   ```csharp
   public class Game : XFramework.XGame
   {
       // 通常不需要重写任何方法，XGame 已处理好了模块初始化与流程驱动
   }
   ```
2. **场景挂载**：在初始场景中创建一个空的 GameObject，挂载该 `Game` 脚本。
3. **编写首个流程**：编写您的 `EntryProcedure` 继承 `MainProcedure` 或 `SceneProcedureBase`。
4. **绑定流程**：在 Inspector 面板中，通过 `Game` 组件上的 `Start Procedure` 下拉框直接选择您编写的初始流程（框架会自动扫描 `Assembly-CSharp` 中的所有流程类）。
5. **开启开发之旅**：按下运行键，畅享极速游戏开发体验！

### 6.2 设置主玩家对象

`XGame` 可以保存玩家当前在世界中的主要化身。该对象可以是角色、动物、载具或自由相机；未设置时自动使用主相机对象。

```csharp
XGame.SetMainPlayer(playerGameObject);
GameObject mainPlayer = XGame.MainPlayer;

// 清除显式设置，恢复使用主相机对象
XGame.SetMainPlayer(null);
```

---
*Created carefully by Antigravity AI.*

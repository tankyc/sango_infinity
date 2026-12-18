namespace Sango.Core
{
    /// <summary>
    /// 武将归属变更原因。
    /// 对应 Open311 的 person_district_change_reason_t，仅用于日志定位与差异化处理，
    /// 不参与存档。
    /// </summary>
    public enum PersonChangeReason
    {
        /// <summary>未指定</summary>
        None = 0,
        /// <summary>入城（从城外/部队回到据点）</summary>
        Entered,
        /// <summary>登用（被招揽加入势力）</summary>
        Employed,
        /// <summary>人事移动（转任到其它据点）</summary>
        Moved,
        /// <summary>被俘虏</summary>
        Captured,
        /// <summary>释放（俘虏被放回在野）</summary>
        Released,
        /// <summary>势力变更</summary>
        ForceChanged,
        /// <summary>军团变更</summary>
        DistrictChanged,
        /// <summary>登场（未发现/未登场转为在野）</summary>
        Appeared,
        /// <summary>下野</summary>
        LeftToWild,
        /// <summary>死亡</summary>
        Died,
        /// <summary>一致性巡检自动修复</summary>
        Fixed,
    }

    /// <summary>
    /// 武将状态与归属治理系统。
    ///
    /// 【设计来源】照搬 Open311 的 System::person_* 处理链：
    ///   person_set_mibun       -> SetState

    ///   person_set_district_id -> SetCorps
    ///   person_enter           -> Enter
    ///   person_change_district -> MoveToCity
    ///   person_set_zaiya       -> LeaveToWild
    ///
    /// 【字段对应】Open311 的三字段位置模型 vs 本项目的字段：
    ///   mibun      &lt;-&gt; state        身份（同时承载官职与生存状态，见 PersonStateType）
    ///   service_   &lt;-&gt; BelongCity   所属据点（组织归属，俸禄/兵役/任免都按它算）
    ///   location_  &lt;-&gt; CurrentCity  当前所在地点（可与 BelongCity 不同，在部队时为 null）
    ///   district_  &lt;-&gt; BelongCorps  所属军团
    ///   （派生）    &lt;-&gt; BelongForce  势力，理论上应恒等于 BelongCorps.BelongForce
    ///
    /// 【不变式】所有业务代码都必须满足，GovernanceValidator 会周期性检查并修复：
    ///   1. 在野（Unemployed）：有 CurrentCity，无 Force / Corps / Troop
    ///   2. 未发现（Invisible）：有 CurrentCity，无 Force / Corps / Troop，且登记在 invisiblePersons
    ///   3. 俘虏（Prisoner）：有 CurrentCity，保留原 Force / Corps（用于登用与释放判定），无 Troop
    ///   4. 在籍（Governor/Commander/Leader/Normal）：有 BelongCity，
    ///      且 BelongForce == BelongCity.BelongForce、BelongCorps == BelongCity.BelongCorps
    ///   5. 死亡（Dead）：无 City / Force / Corps / Troop
    ///   6. Leader 状态只能由 City.UpdateNewLeader 授予，且全势力内同一城只有一人
    ///
    /// 【使用约定】
    ///  - 改变"人在哪、属于谁、什么身份"一律走本类，不要直接给
    ///    state / BelongCity / CurrentCity / BelongCorps / BelongForce / mBelongTroop 赋值。
    ///  - 本类内部允许直写字段（它就是唯一入口），并对每次变更打印中文日志便于追查。
    ///  - 存量代码尚未全部改道，靠 GovernanceValidator 兜底；新增代码必须遵守本约定。
    /// </summary>
    public static class PersonStateSystem
    {
        /// <summary>
        /// 离开势力后被旧主"禁止仕官"的月数（对应 Open311 person_change_district 里的 6）。
        /// 本项目一个月 = 一个回合。
        /// </summary>
        public const int BanMonthsAfterLeavingForce = 6;

        /// <summary>
        /// 设置武将身份（对应 Open311 的 person_set_mibun）。
        ///
        /// 只负责"改身份 + 名册归位"，不负责改所属城/军团；
        /// 需要同时迁城时请用 MoveToCity / Enter。
        /// </summary>
        /// <param name="person">目标武将</param>
        /// <param name="state">新身份</param>
        /// <param name="reason">变更原因，仅用于日志</param>
        public static void SetState(Person person, PersonStateType state, PersonChangeReason reason = PersonChangeReason.None)
        {
            if (person == null)
                return;

            int oldState = person.state;
            int newState = (int)state;
            if (oldState == newState)
                return;

            // 【君主保护】在职君主不能被静默降级为一般 / 太守 / 都督。
            //
            // 【原版依据】Open311 里君主的 mibun_ 只有两种合法变更：
            //   · 继任：force_succeed 先改 force.governor_，再改旧君主的 mibun_
            //     （此时 mGovernor 已不是他，本判定自然放行）；
            //   · 灭亡 / 下野：势力 is_alive 已为 false，本判定同样放行。
            // 除此之外任何"人还在，势力还活着，却把 mibun_ 从 Kunshu 改成一般"的路径，
            // 都是把派生数据（BelongCity/Corps）反向污染身份的结果。
            //
            // 【要解决的现网问题】君主出使别城登庸后，户口（BelongCity）在途中的某条
            // 路径被改到目标城，再经 Recruit 降级为 Normal；此后 loyalty 仍是 100
            // （ResetLoyalty 对君主直接 return），于是出现"身份是一般、忠诚度是君主"的分裂。
            // 这里直接把非法降级挡在治理层入口，并打印调用栈方便定位真正的污染源。
            if (oldState == (int)PersonStateType.Governor
                && state != PersonStateType.Governor
                && state != PersonStateType.Dead
                && state != PersonStateType.Unemployed
                // ForceChanged = 继任 / 劝降投降这类**显式**的君主身份变更，
                // 原版也是先改 force.governor_id_ / 先 set_mibun 再换势力，必须放行。
                && reason != PersonChangeReason.ForceChanged
                && person.BelongForce != null
                && person.BelongForce.IsAlive
                && person.BelongForce.mGovernor == person)
            {
                Sango.Log.Error($"*[身份]{person.Name} 拒绝把在职君主降级为 {state}（原因:{reason}）"
                    + $" 势力:{person.BelongForce.Name} 户口:{person.BelongCity?.Name ?? "无"}"
                    + $" 所在:{person.CurrentCity?.Name ?? "无"}"
                    + $" 调用栈:{new System.Diagnostics.StackTrace(true)}");
                return;
            }

            // 【不变式】在野 / 未发现 的武将不得保留军团归属，也不得保留户口（BelongCity）。
            //
            // `Person.BelongForce` 是派生属性（读 BelongCorps?.BelongForce，Person.cs:48），
            // 军团不清就会留下"在野却仍隶属某势力"的脏数据：
            //   · 返程入城时 City.AddPerson 校验 BelongForce 与本城不一致，刷出
            //     "势力不一致!!" 错误（本次线上日志就是这条）；
            //   · 登用 / 人才搜索 / 势力统计会把在野武将算进原势力。
            //
            // 户口（BelongCity）是"组织归属"，无主武将同样不得持有；位置只记 CurrentCity。
            // 存量代码里仍有直写 state 的路径（绕过本类，如剧本初始化与旧档恢复），
            // 所以在治理层入口统一兜底。清户口仅在已有落点 CurrentCity 时执行，
            // 避免把唯一的位置信息丢掉（两者都为空时交给 GovernanceValidator 安置）。
            if (state == PersonStateType.Unemployed || state == PersonStateType.Invisible)
            {
                if (person.BelongCorps != null)
                {
                    Sango.Log.Warning($"*[身份]{person.Name} 转为{state}但残留军团 {person.BelongCorps.Name}，已清空归属");
                    person.BelongCorps = null;
                }

                if (person.BelongCity != null && person.CurrentCity != null)
                {
                    Sango.Log.Warning($"*[身份]{person.Name} 转为{state}但残留户口 {person.BelongCity.Name}，已清空");
                    City stale = person.BelongCity;
                    stale.RemovePerson(person);
                    stale.RemoveWildPerson(person);
                    stale.RemoveInvisiblePerson(person);
                    person.BelongCity = null;
                }
            }

            person.state = newState;

            // 【与原版对齐】Open311 的 is_alive 是读身份现算的；
            // 本项目的 IsAlive 是独立存储标记，死亡时必须同步，
            // 否则会出现"state 已死亡、IsAlive 仍为 true"，用 IsAlive 过滤的地方会把死人当活人。
            if (state == PersonStateType.Dead)
                person.IsAlive = false;

            Sango.Log.Info($"*[身份]{person.Name} {(PersonStateType)oldState} -> {state} 原因:{reason}");

            // 身份切换后名册要跟着换：城市侧的 6 份名册是按 state 分类登记的，
            // 只改 state 不改名册，就会出现"名单里有人但状态对不上"的分裂
            RebuildRoster(person, (PersonStateType)oldState, state);
        }

        /// <summary>
        /// 入城归位（对应 Open311 的 person_enter）。
        ///
        /// 负责人：迁户口 -> 改所在地 -> 状态归位 -> 标记太守重算。
        /// 俘虏入城不走归顺逻辑，只改所在地并登记进俘虏名单。
        /// </summary>
        /// <param name="person">入城武将</param>
        /// <param name="city">目标据点</param>
        /// <param name="reason">变更原因</param>
        public static void Enter(Person person, City city, PersonChangeReason reason = PersonChangeReason.Entered)
        {
            if (person == null || city == null || person.IsDead)
                return;

            // 俘虏入城：只改所在地，不归顺。对应 Open311 person_enter 对 horyo 的特判
            if (person.IsPrisoner)
            {
                if (person.CurrentCity != city)
                    person.ChangeCurrentCity(city);
                city.AddCaptive(person);
                return;
            }

            City oldCity = person.BelongCity;
            Corps oldCorps = person.BelongCorps;
            Corps cityOrigCorps = city.BelongCorps;

            // 目标是无主空城：入城即下野（对应 Open311 中 service 无 district 的情形）
            if (city.BelongForce == null)
            {
                LeaveToWild(person, city, PersonChangeReason.LeftToWild);
                return;
            }

            // 【外势力在职武将不得入城】原版 person_enter 只处理"自己势力的据点"
            // （service_->get_force_id() == 入城据点所属势力），敌人进城要么是俘虏
            // （上面已单独处理），要么是换势力的显式事务（person_change_force → 本类 Recruit）。
            //
            // 【要解决的问题】返程任务的 missionTarget 一旦被写成敌城，
            // 到达时 City.OnPersonReturnCity → 本方法会把户口直接迁进敌城；
            // 下一回合读档走 Person.OnScenarioPrepare 的 Governor 分支时，
            // BelongForce 会按 BelongCity 重算成敌势力，于是 mibun_ 被降成一般武将 ——
            // 表现就是"君主回来卡在别的城市、身份变成一般，但忠诚度还是君主的"。
            // 这里拒绝迁户口，并让他就地改挂返程回本势力据点。
            if (person.BelongForce != null
                && person.BelongForce != city.BelongForce
                && IsInServiceState((PersonStateType)person.state))
            {
                Sango.Log.Error($"*[入城]{person.Name}（{person.BelongForce.Name}）不能进入"
                    + $"{city.Name}（{city.BelongForce?.Name ?? "无主"}），已改为按归属遣返"
                    + $" 调用栈:{new System.Diagnostics.StackTrace(true)}");
                RepatriatePerson(person, person.CurrentCity ?? city, PersonChangeReason.ForceChanged);
                return;
            }

            // 【原版对齐】君主进入己方势力的据点 → 该据点改挂君主所在军团。
            // 这是 Open311 person_enter 的第一句（is_kunshu && 同势力 → building_change_district）。
            // 语义是"君主在哪，哪就是第一军团"：若不改挂，君主带兵打下的城会留在原军团，
            // 出现"主城在 A 军团、君主本人却挂 B 军团"的分裂，
            // 进而让 CapitalCorps（= 君主所在军团）与实际主城对不上。
            //
            // 【修复：君主不在第一军团时不得改挂城市】
            // 老存档 / 重编军团可能把君主挂进支军团（GovernanceValidator 也只会告警）。
            // 若照旧执行，君主经过或入驻的每一座己方城池都会被静默拉进那个支军团 ——
            // 玩家看到的就是"我的城下一回合自动被编入第二军团，还改不回来"。
            // 此时保持城市原归属，另外记一条告警，提示把君主归回第一军团。
            if (person.IsGovernor
                && city.BelongForce == person.BelongForce
                && person.BelongCorps != null
                && city.BelongCorps != person.BelongCorps)
            {
                if (person.BelongCorps.IsCaptainCorps)
                {
                    Sango.Log.Info($"*[军团]{person.Name}（君主）进入 {city.Name}，该城改挂 {person.BelongCorps.Name}");
                    CityStateSystem.SetCorps(city, person.BelongCorps);
                }
                else
                {
                    Sango.Log.Warning($"*[军团]君主 {person.Name} 当前挂在 {person.BelongCorps.Name}（非第一军团），"
                        + $"进入 {city.Name} 时不再改挂该城军团；请用重编 / 解散军团把君主归回第一军团");
                }
            }

            // 未发现/在野 转为在籍
            if (person.IsWild || person.Invisible)
            {
                city.RemoveWildPerson(person);
                city.RemoveInvisiblePerson(person);

                // 【顺序：必须先迁户口、再改身份】
                // RebuildRoster 以 BelongCity 为登记口径，而 City.AddPerson 会校验
                // BelongForce 与本城一致（City.cs:1143-1151）。旧顺序是"先 SetState(Normal)、
                // 后 ChangeBelongCity"，于是名册登记用的是**旧户口**：
                // 武将若因城陷/灭国残留了旧军团，就会在 AddPerson 里撞上
                // "<城><势力> -> allPersons 添加 <武将><旧势力> 势力不一致!!"。
                //
                // 在野分支的 ChangeBelongCity 会主动清空军团（Person.cs:3041-3050），
                // 所以这里再显式归到本城军团 —— "在野入城 = 归顺本城势力"，
                // 与原先 SetState 之后由 SyncFromCity 同步的结果一致，只是顺序正确。
                if (person.BelongCity != city)
                    person.ChangeBelongCity(city);
                if (person.BelongCorps != city.BelongCorps)
                    person.BelongCorps = city.BelongCorps;

                SetState(person, PersonStateType.Normal, reason);
            }

            // 第一步：户ロ（内部维护 allPersons 名册与势力/军团同步）
            if (person.BelongCity != city)
                person.ChangeBelongCity(city);
            else
                SyncFromCity(person);

            // 第二步：所在地
            if (person.CurrentCity != city)
                person.ChangeCurrentCity(city);

            // 第三步：旧城太守重算 + 新城太守重算
            if (oldCity != null && oldCity != city)
                oldCity.NeedUpdateLeader();
            city.NeedUpdateLeader();

            // 第四步：新旧军团都督重算（对应 Open311 person_enter 末尾的
            // district_appoint_totoku(old_district) / district_appoint_totoku(new_district)）。
            // 军团人员进出会改变"官职等级 -> 统率"的最优解，不重算会出现
            // "都督已经调走，军团还在用旧都督"的悬空状态。
            Corps newCorps = city.BelongCorps;
            if (oldCorps != newCorps)
            {
                if (oldCorps != null)
                {
                    if (oldCorps.mComander == person || oldCorps.Comander == person.Id || oldCorps.playerCommanderId == person.Id)
                    {
                        oldCorps.mComander = null;
                        oldCorps.Comander = 0;
                        if (oldCorps.playerCommanderId == person.Id)
                            oldCorps.playerCommanderId = 0;
                        if (person.IsCommander && !person.IsGovernor)
                            SetState(person, PersonStateType.Normal, reason);
                    }
                    CityStateSystem.AppointTotoku(oldCorps);
                }
                if (newCorps != null)
                    CityStateSystem.AppointTotoku(newCorps);
            }
            if (cityOrigCorps != null && cityOrigCorps != oldCorps && cityOrigCorps != newCorps)
                CityStateSystem.AppointTotoku(cityOrigCorps);

            Sango.Log.Info($"*[{reason}]{person.Name} 入城 {city.Name}");
        }

        /// <summary>
        /// 登用归顺：把武将（俘虏 / 在野 / 未发现 / 他势力在职）收编进目标城的势力。
        /// 对应 Open311 的 System::person_change_force。
        ///
        /// 完整事务：摘部队 -> 摘全部旧名册 -> 清命令 -> 切归属 -> 身份转一般 -> 登记新名册。
        /// 与 Enter 的区别：Enter 遇到俘虏只改所在地（不归顺），Recruit 才是"收编"的语义。
        /// </summary>
        /// <param name="person">武将</param>
        /// <param name="city">归顺后所属城</param>
        /// <param name="reason">变更原因</param>
        /// <param name="keepTroop">是否保留当前所在部队（主将战场倒戈换旗时传 true，不解散/摘除部队且保留当前站位）</param>
        public static void Recruit(Person person, City city, PersonChangeReason reason = PersonChangeReason.Employed, bool keepTroop = false)
        {
            if (person == null || city == null || person.IsDead)
                return;

            // 无主城没有势力可归顺
            if (city.BelongForce == null)
            {
                Sango.Log.Error($"*[登用]{person.Name} 归顺失败：{city.Name} 是无主城");
                return;
            }

            City oldCity = person.BelongCity;
            City oldCurrent = person.CurrentCity;

            // 【君主不可被收编】在职君主只能通过"继任"或"势力灭亡（force_ruin 的投降分支）"
            // 改变归属；原版 person_change_force 的调用方在收编君主之前都已先把 mibun_ 改掉
            // （s11_sys_scen_force.cpp:976-982），因此走到这里仍是 Kunshu 的只有非法路径。
            //
            // 【为什么必须在改归属之前拦】下面第 4 步会先写 person.BelongCorps，
            // 一旦写完，person.BelongForce 就变成"目标城势力"，
            // 第 5 步的 staysGovernor 判定必然为 false，于是君主被降级成一般武将；
            // 同时户口也落到目标城 —— 就是"君主出去登庸，回来卡在别的城、身份变一般"。
            Force originForce = person.BelongForce;
            Corps oldCorps = person.BelongCorps;
            if (person.IsGovernor
                && originForce != null && originForce.IsAlive
                && originForce.mGovernor == person
                && originForce != city.BelongForce)
            {
                Sango.Log.Error($"*[登用]{person.Name} 是 {originForce.Name} 的君主，不能作为武将收编进"
                    + $" {city.Name}（{city.BelongForce?.Name ?? "无主"}），本操作已取消"
                    + $" 调用栈:{new System.Diagnostics.StackTrace(true)}");
                return;
            }

            // 1. 摘部队（经部队接口，保证双向一致）。
            //    随军俘虏必须走 RemoveCaptive：RemovePerson 会按"部队成员"处理，
            //    可能触发"成员摘光即解散"分支，把部队误销毁。
            //    keepTroop=true 仅用于战场主将带队换旗倒戈（#11）：保留部队与主将站位，不摘队。
            if (!keepTroop && person.mBelongTroop != null)
            {
                Troop oldTroop = person.mBelongTroop;
                if (oldTroop.captiveList.Contains(person))
                    oldTroop.RemoveCaptive(person);
                else
                    oldTroop.RemovePerson(person);
            }

            // 1.5 摘除原势力/军团/城池残留职务及禁仕/俸禄/收押状态（必须在切换归属前完成）
            if (originForce != null && originForce != city.BelongForce && originForce.mCounsellor == person)
                originForce.ChangeCounsellor(null);

            if (oldCorps != null && oldCorps != city.BelongCorps
                && (oldCorps.mComander == person || oldCorps.Comander == person.Id || oldCorps.playerCommanderId == person.Id))
            {
                oldCorps.mComander = null;
                oldCorps.Comander = 0;
                if (oldCorps.playerCommanderId == person.Id)
                    oldCorps.playerCommanderId = 0;
                oldCorps.NeedUpdateCommander();
            }

            if (oldCity != null && oldCity != city && oldCity.Leader == person)
            {
                oldCity.Leader = null;
                oldCity.NeedUpdateLeader();
            }

            person.prisonTimer = 0;
            person.SetBonusDone(false);
            if (city.BelongForce.mGovernor != null && person.BannedKunshuId == city.BelongForce.mGovernor.Id)
            {
                person.BannedKunshuId = -1;
                person.BanTimer = 0;
            }

            // 2. 摘除全部旧名册：在籍 / 在野 / 未发现 / 俘虏 四份都要清，
            //    否则会出现"人已经在新势力，旧城名册里还挂着"的双份脏数据
            if (oldCity != null)
            {
                oldCity.RemovePerson(person);
                oldCity.RemoveWildPerson(person);
                oldCity.RemoveInvisiblePerson(person);
                oldCity.RemoveCaptive(person);
            }

            if (oldCurrent != null && oldCurrent != oldCity)
            {
                oldCurrent.RemovePerson(person);
                oldCurrent.RemoveWildPerson(person);
                oldCurrent.RemoveInvisiblePerson(person);
                oldCurrent.RemoveCaptive(person);
            }

            originForce?.BeCaptiveList.Remove(person);

            // 3. 清命令（在途任务不能跨势力保留）
            person.ClearMission();

            // 4. 切换归属（势力由军团派生，与 Open311 person_change_force 一致）
            person.BelongCity = city;
            person.BelongCorps = city.BelongCorps;
            // BelongForce 派生自 BelongCorps（对齐原版 get_force_id = district_->force_），无需单独赋值

            // 5. 身份归位
            Force recruitForce = city.BelongForce;
            bool staysGovernor = person.IsGovernor && recruitForce != null && recruitForce.mGovernor == person;
            if (!staysGovernor)
                SetState(person, PersonStateType.Normal, reason);

            // 6. 所在地与在籍名册
            if (!city.allPersons.Contains(person))
                city.AddPerson(person);

            if (person.CurrentCity == null)
            {
                // 位置未知（新生成/数据异常）：只能直接落到新城
                person.ChangeCurrentCity(city);
            }
            else if (!keepTroop && person.CurrentCity != city)
            {
                // 在部队里的非倒戈人员：先确保脱离部队，再让他自己走回新主城
                if (person.mBelongTroop != null)
                {
                    Troop troop = person.mBelongTroop;
                    bool isLeader = troop.Leader == person;
                    troop.RemovePerson(person);
                    if (!isLeader)
                        Sango.Log.Info($"*[登用]{person.Name} 脱离原部队副将位，转入返程");
                }

                ReturnHome(person);
            }

            // 7. 新旧城太守与旧军团都督重算
            oldCity?.NeedUpdateLeader();
            city.NeedUpdateLeader();
            if (oldCorps != null && oldCorps != city.BelongCorps)
                CityStateSystem.AppointTotoku(oldCorps);

            Sango.Log.Info($"*[{reason}]{person.Name} 归顺 -> {city.Name}（{city.BelongForce.Name}）");
        }

        /// <summary>
        /// 【求仕】在野武将主动求仕被接纳后的入仕入口。
        ///
        /// 【与 Recruit 的关系】身份切换、名册维护、返程全部复用 <see cref="Recruit"/>；
        /// 本方法只补三件事：入仕前复核（等待答复期间状态可能已变）、忠诚初值、对外事件。
        /// 登用是势力主动挖人（有概率判定），求仕是武将主动投奔（概率已在月初掷过），
        /// 因此这里不能再做一次成功率判定。
        ///
        /// 【忠诚初值】70 + 相性加成（每档 +3）+ 关系武将在该势力（+5），截断 70..95。
        /// 比普通登用的固定 80 更细腻：相性越近、有旧识，初忠越高。
        /// </summary>
        /// <param name="person">求仕武将（必须仍在野）</param>
        /// <param name="force">目标势力</param>
        /// <param name="city">接收城（必须属于该势力且是都市）</param>
        /// <returns>入仕成功返回 true；时局已变返回 false</returns>
        public static bool JoinByPetition(Person person, Force force, City city)
        {
            if (person == null || force == null || city == null) return false;
            if (!person.IsWild || !person.IsAlive || person.IsDead) return false;
            if (!force.IsAlive || !force.IsNormal) return false;
            if (city.BelongForce != force || !city.IsCity()) return false;
            // 【必须判空】城有势力但军团为空（数据异常 / 城刚易主）时 Recruit 会把
            // BelongCorps 写成 null，人变成"有城无势力"的脏数据；这里直接拒绝。
            if (city.BelongCorps == null) return false;
            if (force.mGovernor == null || !force.mGovernor.IsAlive) return false;
            if (person.IsBannedFrom(force)) return false;
            if (person.seekOfficeCooldownTimer > 0
                && person.seekOfficeCooldownForceId == force.Id) return false;

            // 忠诚初值：相性档 + 关系加成（求仕是主动投奔，比登用略高）
            int aishouLevel = PersonSeekOfficeRules.AishouLevel(
                person.CompatibilityDistance(force.mGovernor), 25);
            int loyalty = 70 + (PersonSeekOfficeRules.MaxAishouLevel - aishouLevel) * 3;
            if (PersonSeekOfficeRules.HasRelationInForce(person, force))
                loyalty += 5;
            if (loyalty < 70) loyalty = 70;
            else if (loyalty > 95) loyalty = 95;
            person.loyalty = loyalty;

            // 身份 / 名册 / 返程全部交给 Recruit：
            // 人不在接收城时它会挂 PersonReturn 让武将自己走过去（与原版登用一致），不瞬移。
            Recruit(person, city, PersonChangeReason.Employed);

            GameEvent.OnPersonSeekOfficeAccepted?.Invoke(person, force, city);
            return true;
        }

        /// <summary>
        /// 就地掉头回所属城（对应 Open311 的 exec_return_command）。
        ///
        /// 已在所属城时只清任务；还在路上时改挂返程任务，
        /// 由 UpdateMission 逐回合走回去，到家后再由 OnPersonReturnCity 入城归位。
        /// </summary>
        /// <param name="person">武将</param>
        public static void ReturnHome(Person person)
        {
            if (person == null || person.IsDead)
                return;

            // 已经无势力：无家可回 —— **就地落野**，不能只清任务。
            //
            // 【为什么"只 ClearMission"是错的】
            // ClearMission 只是把 missionType 归零，人还停在半路：
            //   · 户口（BelongCity）可能还指着一个已经不存在的势力下的城；
            //   · 既不在任何城的在籍名册、也不在野，玩家在任何列表里都找不到他；
            //   · 更要命的是 Scenario.UpdateActors 会把"missionType == 0"的条目
            //     从 actor 表里清掉 —— 之后再也不会执行任何一次 UpdateMission，
            //     等于这个人被永久冻结在路上（就是玩家说的"出去的人回不来"）。
            // LeaveToWild 会一次性做全：清任务 + 摘部队 + 清归属 + 改身份 + 登记在野名册，
            // 落到他的 CurrentCity，之后由搜索 / 登用 / 归属巡检正常接管。
            if (person.BelongForce == null)
            {
                LeaveToWild(person);
                return;
            }

            City service = person.BelongCity;

            // 【原版对齐】所属城可能已被敌方攻陷（城陷时在途武将不改户口，service 继续
            // 指向陷落城）。此时"回家"会回到敌城，且到达后 Enter 会把户口落到敌城。
            // 改去本势力都城 —— 到达后 Enter 会正常迁户口与军团。
            if (service != null && service.BelongForce != null && service.BelongForce != person.BelongForce)
            {
                // 【玩家委任军团边界】所属城已陷落时，支军团成员优先回本军团的返程城，
                // 而不是一律改返势力都城（第一军团）。
                City fallback = null;
                if (person.BelongForce.IsPlayer && person.BelongCorps != null
                    && !person.BelongCorps.IsCaptainCorps)
                    fallback = person.BelongCorps.GetReturnCity(service);

                if (fallback == null)
                {
                    City capital = person.BelongForce.CapitalCity;
                    // 【修复】都城必须真的属于本势力：CapitalCity 是派生值（君主所在城），
                    // 君主户口残留在已易主的城时会返回敌城。若不校验，这里会把返程任务设成"回敌城"，
                    // 到达后 Enter 拒绝、再调 ReturnHome 又设回敌城 —— 每回合刷错误日志的死循环。
                    if (capital != null && capital.BelongForce == person.BelongForce)
                        fallback = capital;
                }

                if (fallback != null)
                {
                    Sango.Log.Info($"*[在途]{person.Name} 的所属城 {service.Name} 已属 {service.BelongForce.Name}，"
                                    + $"改返 {fallback.Name}");
                    service = fallback;
                }
                else
                {
                    // 连有效都城都没有 —— 就地落野，否则清完任务人就被 actor 表丢掉、永久冻结在半路
                    Sango.Log.Warning($"*[在途]{person.Name} 的所属城 {service.Name} 已属 {service.BelongForce.Name}，且本势力无可回据点，转为在野");
                    LeaveToWild(person);
                    return;
                }
            }

            if (service == null)
            {
                // 没有所属城（势力已灭/城已失）：同样不能只清任务 ——
                // missionType 归零后 UpdateActors 会把条目从 actor 表清掉，
                // 这个人就再也不会被推进。就地落野，交给搜索 / 登用 / 巡检接管。
                LeaveToWild(person);
                return;
            }

            // 可达性校验：若当前所在城到目标城在路网上不可达，回退主公城（仍不可达则原地下野）
            City fromCity = person.CurrentCity;
            if (fromCity != null && !IsCityReachable(fromCity, service))
            {
                City capital = person.BelongForce.CapitalCity;
                if (capital != null && capital != service
                    && capital.BelongForce == person.BelongForce
                    && IsCityReachable(fromCity, capital))
                {
                    Sango.Log.Info($"*[在途]{person.Name} 无法从 {fromCity.Name} 抵达 {service.Name}，改返主公城市 {capital.Name}");
                    service = capital;
                }
                else
                {
                    Sango.Log.Warning($"*[在途]{person.Name} 从 {fromCity.Name} 无法抵达所属城与主公城，转为原地下野");
                    LeaveToWild(person, fromCity, PersonChangeReason.ForceChanged);
                    return;
                }
            }

            // 已经在目的地：任务没有意义了，清掉即可
            if (person.CurrentCity == service)
            {
                person.ClearMission();
                return;
            }

            person.SetMission(MissionType.PersonReturn, service);
        }

        /// <summary>
        /// 城陷时把"户口仍挂在本城"的在途/出征武将迁到同势力有效据点。
        ///
        /// 对齐 Open311 的 unit_reset_service（s11_sys_scen_unit.cpp:751-844）：
        ///   ① 同军团都督据点 ② 君主据点（仍有效时）③ 最近己方据点，
        ///   并用"目标 == 陷落城 → 跳过"打破"君主据点即陷落城"的循环。
        /// 在途者（非部队）额外对齐 person_escape（s11_sys_event_capture.cpp:487-518）：
        ///   改户口后重设返程任务，走到新据点再入城归位。
        ///
        /// 【为什么需要】城陷循环只处理"物理在城"者，在途/出征者的户口会留在
        /// 已易主的城，污染 CapitalCity（mGovernor?.BelongCity）派生值，
        /// 进而让下一座城陷的 escapeCity 选到敌城。
        /// </summary>
        /// <param name="person">武将（户口必须仍挂 fallCity）</param>
        /// <param name="fallCity">被攻陷的城</param>
        public static void RelocateHomeOnCityFall(Person person, City fallCity)
        {
            if (person == null || person.IsDead || fallCity == null)
                return;
            if (person.BelongCity != fallCity)
                return;  // 户口不在陷落城，无需迁移
            if (person.BelongForce == null)
                return;  // 无势力：走灭亡分支（LeaveToWild）

            City newHome = ResolveFallReturnPoint(person, fallCity);
            if (newHome == null || newHome == fallCity)
                return;  // 没有其它同势力据点，维持现状（后续按最后一城处理）

            // 君主迁都前记录势力与原军团（dissolve 合并方向用）
            Force force = person.BelongForce;
            Corps oldCorps = person.IsGovernor ? person.BelongCorps : null;

            Sango.Log.Info($"*[城陷]{person.Name} 户口自 {fallCity.Name} 迁至 {newHome.Name}（{(person.mBelongTroop != null ? "随军出征" : "在途")}）");
            person.ChangeBelongCity(newHome);

            // 【原版对齐】君主跨军团迁都：对齐 unit_reset_service 的 district_dissolve
            //（s11_sys_scen_unit.cpp:832-835 → s11_sys_scen_district.cpp:88-133）。
            // 君主户口迁到别的军团城时，把目标城军团整体并入君主原军团（第1军团），
            // 保证"君主 ∈ 第1军团"不变式。
            if (person.IsGovernor && oldCorps != null && newHome.BelongCorps != null
                && newHome.BelongCorps != oldCorps)
            {
                Sango.Log.Info($"*[迁都]{person.Name} 迁都 {newHome.Name}：军团 {newHome.BelongCorps.Name} 并入 {oldCorps.Name}");
                force.MergeCorps(newHome.BelongCorps, oldCorps);
            }

            // 在途者（非部队）对齐 person_escape：改户口后重设返程任务
            if (person.mBelongTroop == null)
            {
                person.ClearMission();
                person.SetMission(MissionType.PersonReturn, person.BelongCity);
            }
        }

        /// <summary>
        /// 城陷后对"户口仍挂在陷落城"的本势力武将做一次全量巡检并迁走户口。
        ///
        /// 【为什么需要】<see cref="RelocateHomeOnCityFall"/> 是逐人入口，而
        /// <c>City.OnFall</c> 的城陷主循环只遍历本城的 <c>allPersons</c> 名册。
        /// 这份名册正常与"BelongCity == 本城"一一对应，但读档 / 编辑器 /
        /// 历史版本留下的归属分裂会让"户口挂本城、却不在名册里"的武将漏网；
        /// 另外 <c>OnWillChangeToCity</c> 前置检查失败的武将会保留原户口。
        /// 漏网者的户口会一直指向已易主的城，污染 <c>Force.GovernorCity</c> /
        /// <c>Force.CapitalCity</c> 派生值，让下一座城陷的 escapeCity 选到敌城。
        ///
        /// 【原版对齐】Open311 改旗时是按"户口指向"全量扫，而不是按"人在不在本城"：
        ///   s11_sys_scen_building.cpp:603-608
        ///     <code>
        ///     for (unit_id_t i : get_active_units())
        ///     {
        ///         Unit* unit = get_unit(i);
        ///         if (utils::is_alive(unit) and unit->get_service_id() == id)
        ///             unit_reset_service(unit);
        ///     }
        ///     </code>
        ///   即所有 service_id（户口）指向本据点的部队都要重设据点，与部队当前站位无关。
        ///
        /// 【调用时机】必须在城池改旗之前执行：<see cref="ResolveFallReturnPoint"/> 的
        /// "最近己方据点"读的是 <c>fallCity.BelongForce</c>，改旗后那里已经是攻方势力，
        /// 会把人迁进敌城。
        ///
        /// 【幂等】只处理"BelongForce == force 且 BelongCity == fallCity"的武将，
        /// 已由城陷主循环迁走的人自然被跳过，因此可以安全重复调用。
        /// </summary>
        /// <param name="force">陷落前的守方势力（本势力武将的归属锚点）</param>
        /// <param name="fallCity">被攻陷的城</param>
        /// <returns>实际迁走户口的武将数</returns>
        public static int RelocateHomesOnCityFall(Force force, City fallCity)
        {
            if (force == null || fallCity == null)
                return 0;

            Scenario scenario = Scenario.Cur;
            if (scenario == null || scenario.personSet == null)
                return 0;

            int relocated = 0;
            // SangoObjectSet 的下标从 1 开始，0 号位是默认无效值（同 Force.Ruin 的扫描口径）
            Person[] persons = scenario.personSet.objects;
            for (int i = 1; i < persons.Length; i++)
            {
                Person person = persons[i];
                if (person == null || person.IsDead)
                    continue;
                // 只处理本势力、且户口仍挂陷落城的武将
                if (person.BelongForce != force || person.BelongCity != fallCity)
                    continue;

                RelocateHomeOnCityFall(person, fallCity);
                if (person.BelongCity != fallCity)
                {
                    relocated++;
                }
                else
                {
                    // 仍挂陷落城：ResolveFallReturnPoint 找不到任何有效的同势力据点
                    //（通常是该势力只剩这一座城，或据点已全部易主）。
                    // 后续由势力灭亡流程 / 归属自愈接管，这里只留一条可回溯的日志。
                    Sango.Log.Warning($"*[城陷]{person.Name} 户口仍挂在 {fallCity.Name}，暂无可迁的同势力据点");
                }
            }

            return relocated;
        }

        /// <summary>
        /// 城陷后的"迁户口目标"计算，对齐 unit_reset_service 的三级优先级，
        /// 用"目标 == 陷落城 → 跳过"避免选回被攻陷的城本身。
        /// </summary>
        private static City ResolveFallReturnPoint(Person person, City fallCity)
        {
            Force force = person.BelongForce;
            Corps corps = person.BelongCorps;

            // ① 同军团都督据点
            if (corps != null && corps.mComander != null && corps.mComander != person
                && corps.mComander.IsAlive && !corps.mComander.IsDead
                && corps.mComander.BelongCity != null
                && corps.mComander.BelongCity != fallCity
                && corps.mComander.BelongCity.BelongForce == force)
            {
                return corps.mComander.BelongCity;
            }

            // ② 君主据点（仍有效且不等于陷落城）
            //    用 GovernorCity（无兜底）而不是 CapitalCity：后者在君主户口已易主时会
            //    自行按"都督 → 君主 → 最近"兜底选城，会把 ③ 的同军团最近据点抢掉，
            //    破坏原版"同军团优先"的顺序。
            //
            // 【玩家委任军团边界】玩家势力的支军团成员跳过这一步，直接走 ③：
            // 回自己的军团，而不是因为"同军团都督据点不可用"被塞回第一军团（君主据点）。
            // AI 势力以"势力"为个体单位，保留原版顺序。
            bool playerSubCorps = force != null && force.IsPlayer
                                  && corps != null && !corps.IsCaptainCorps;
            City capital = force != null ? force.GovernorCity : null;
            if (!playerSubCorps && capital != null && capital != fallCity && capital.BelongForce == force)
            {
                return capital;
            }

            // ③ 同军团最近据点（优先）：对齐 unit_reset_service 的
            //    get_building_list(district == 军团) 优先于 force == 势力 的两级 fallback。
            //    这能避免"君主在军团还有其它城时被迁到别军团"，只有军团无城才跨军团。
            if (corps != null)
            {
                City sameCorpsNearest = null;
                int bestDist = int.MaxValue;
                corps.ForEachCity(c =>
                {
                    if (c == fallCity)
                        return;
                    int d = fallCity.Distance(c);
                    if (d < bestDist)
                    {
                        bestDist = d;
                        sameCorpsNearest = c;
                    }
                });
                if (sameCorpsNearest != null)
                    return sameCorpsNearest;
            }

            // ④ 同势力最近据点（GetNearnestForceCity 内部有 BelongForce 过滤）
            return fallCity.GetNearnestForceCity();
        }

        /// <summary>
        /// 某据点易主/被摧毁时，取消所有"以该据点为目的地"的在途任务。
        ///
        /// 对应 Open311 的 cancel_all_order(BuildingForceChanged) +
        /// can_cancel_move_order 里的"目的地 == 变更据点"判定，
        /// 处置沿用 exec_return_command：就地掉头回出发城。
        ///
        /// 注意只取消"目的地是该城"的任务：路过该城、或目的地是别处的武将不受影响
        /// —— 原版同样只按目的地匹配，不做路径重算。
        /// </summary>
        /// <param name="city">发生归属变更的据点</param>
        /// <returns>被取消的任务数</returns>
        public static int CancelMissionsToCity(City city)
        {
            if (city == null)
                return 0;

            Scenario scenario = Scenario.Cur;
            if (scenario == null)
                return 0;

            // 先取快照：取消过程会修改在途表
            System.Collections.Generic.List<Person> targets = new System.Collections.Generic.List<Person>();
            System.Collections.Generic.IReadOnlyList<Person> actors = scenario.Actors;
            for (int i = 0; i < actors.Count; i++)
            {
                Person person = actors[i];
                if (person == null || !person.IsAlive || person.IsDead)
                    continue;
                if (IsDestinationOf(person, city))
                    targets.Add(person);
            }

            for (int i = 0; i < targets.Count; i++)
            {
                Person person = targets[i];
                Sango.Log.Info($"*[在途]{person.Name} 的目的地 {city.Name} 归属变更，任务取消，改为返程");
                ReturnHome(person);
            }

            return targets.Count;
        }

        /// <summary>
        /// 判断该在途武将的任务目的地是否就是指定据点。
        /// 各任务存放目的地的字段不同，这里集中处理，避免调用方各写一套判断。
        /// </summary>
        /// <param name="person">在途武将</param>
        /// <param name="city">据点</param>
        /// <returns>目的地是否为该据点</returns>
        private static bool IsDestinationOf(Person person, City city)
        {
            switch ((MissionType)person.missionType)
            {
                // 这三个任务的目的地直接存在 missionTarget（城 Id）
                case MissionType.PersonReturn:
                case MissionType.PersonDiplomacy:
                case MissionType.PersonCityStrategy:
                    return person.missionTarget == city.Id;

                // 招募任务：missionTarget 是被招募的武将，目的地城存在 missionParams1
                case MissionType.PersonRecruitPerson:
                    return person.missionParams1 == city.Id;

                default:
                    return false;
            }
        }

        /// <summary>
        /// 迁城（对应 Open311 的 person_change_district）。
        ///
        /// <summary>
        /// 判断两个据点之间在地图路网上是否可达（子城/关隘按主城归一化，与 Person.DoMove 口径一致）。
        /// </summary>
        /// <param name="from">起点据点</param>
        /// <param name="to">终点据点</param>
        /// <returns>同一主城或存在最短路径时返回 true</returns>
        public static bool IsCityReachable(City from, City to)
        {
            if (from == null || to == null)
                return false;

            City normalizedFrom = from.BelongCity ?? from;
            City normalizedTo = to.BelongCity ?? to;
            if (normalizedFrom == normalizedTo)
                return true;

            Scenario scenario = Scenario.Cur;
            if (scenario == null)
                return false;

            System.Collections.Generic.List<City> path = scenario.FindShortestPath(normalizedFrom, normalizedTo);
            return path != null && path.Count > 1;
        }

        /// <summary>
        /// 从指定据点出发，为给定势力寻找一个属于该势力且路网可达的落脚城市（优先主公城市）。
        /// </summary>
        /// <param name="force">目标势力</param>
        /// <param name="from">出发据点（null 表示无需路径校验）</param>
        /// <returns>可达据点；势力已灭或均不可达时返回 null</returns>
        public static City FindReachableCityOfForce(Force force, City from)
        {
            if (force == null || !force.IsAlive)
                return null;

            City capital = force.CapitalCity;
            if (capital != null && capital.BelongForce == force
                && (from == null || IsCityReachable(from, capital)))
                return capital;

            City found = null;
            force.ForEachCity(c =>
            {
                if (found != null || c == null || c.BelongForce != force)
                    return;
                if (from == null || IsCityReachable(from, c))
                    found = c;
            });
            return found;
        }

        /// <summary>
        /// 按 #12 规则遣返武将：
        /// 1. 若在正常出征部队中，先销毁该部队并对全队成员从部队所在城执行遣返；
        /// 2. 遣返目标按 原所属城市（可达） -> 主公城市（可达） -> 原地下野 顺序判定；
        /// 3. 随行但未抵达目标城的武将更新 BelongCity/BelongCorps 并挂 PersonReturn 沿路走回。
        /// </summary>
        /// <param name="person">待遣返武将</param>
        /// <param name="fromCity">触发遣返的起点城市</param>
        /// <param name="reason">变更原因</param>
        public static void RepatriatePerson(Person person, City fromCity = null, PersonChangeReason reason = PersonChangeReason.ForceChanged)
        {
            if (person == null || person.IsDead)
                return;

            if (person.IsTemporary)
            {
                Scenario.Cur?.Remove(person);
                return;
            }

            if (person.IsPrisoner)
            {
                Release(person, fromCity ?? person.CurrentCity, reason);
                return;
            }

            Troop troop = person.mBelongTroop;
            if (troop != null)
            {
                if (troop.captiveList.Contains(person))
                {
                    troop.RemoveCaptive(person);
                }
                else
                {
                    // #12：跨势力迁城/异常入城时直接销毁部队，并从部队当前所在城遣返全体成员
                    City troopAt = troop.CurrentCity ?? fromCity ?? person.CurrentCity;
                    System.Collections.Generic.List<Person> troopMembers = new System.Collections.Generic.List<Person>(3);
                    if (troop.Leader != null) troopMembers.Add(troop.Leader);
                    if (troop.Member1 != null && !troopMembers.Contains(troop.Member1)) troopMembers.Add(troop.Member1);
                    if (troop.Member2 != null && !troopMembers.Contains(troop.Member2)) troopMembers.Add(troop.Member2);

                    troop.Clear();

                    bool handledSelf = false;
                    for (int i = 0; i < troopMembers.Count; i++)
                    {
                        Person mem = troopMembers[i];
                        if (mem == null || mem.IsDead || !mem.IsAlive || mem.IsTemporary)
                            continue;
                        if (mem == person)
                            handledSelf = true;
                        if (troopAt != null && mem.CurrentCity != troopAt)
                            mem.ChangeCurrentCity(troopAt);
                        RepatriatePerson(mem, troopAt, reason);
                    }
                    if (handledSelf)
                        return;
                }
            }

            City startCity = fromCity ?? person.CurrentCity ?? person.BelongCity;
            if (startCity != null && person.CurrentCity != startCity)
                person.ChangeCurrentCity(startCity);

            Force force = person.BelongForce;
            if (force == null || !force.IsAlive)
            {
                LeaveToWild(person, startCity, reason);
                return;
            }

            City dest = null;
            City origCity = person.BelongCity;
            if (origCity != null && origCity.BelongForce == force
                && (startCity == null || IsCityReachable(startCity, origCity)))
            {
                dest = origCity;
            }
            else
            {
                City capital = force.CapitalCity;
                if (capital != null && capital.BelongForce == force)
                {
                    if (startCity == null || IsCityReachable(startCity, capital))
                        dest = capital;
                }
                else
                {
                    dest = FindReachableCityOfForce(force, startCity);
                }
            }

            if (dest == null)
            {
                Sango.Log.Warning($"*[遣返]{person.Name}（{force.Name}）原所属城与主公城均不可达，原地下野");
                LeaveToWild(person, startCity, reason);
                return;
            }

            if (person.CurrentCity == dest)
            {
                person.ClearMission();
                Enter(person, dest, reason);
                return;
            }

            Corps oldCorps = person.BelongCorps;
            if (person.BelongCity != dest)
            {
                if (oldCorps != null && oldCorps != dest.BelongCorps
                    && (oldCorps.mComander == person || oldCorps.Comander == person.Id || oldCorps.playerCommanderId == person.Id))
                {
                    oldCorps.mComander = null;
                    oldCorps.Comander = 0;
                    if (oldCorps.playerCommanderId == person.Id)
                        oldCorps.playerCommanderId = 0;
                    oldCorps.NeedUpdateCommander();
                }

                person.ChangeBelongCity(dest);
            }

            person.ClearMission();
            person.SetMission(MissionType.PersonReturn, dest);
            Sango.Log.Info($"*[遣返]{person.Name} 自 {startCity?.Name ?? "无"} 遣返 {dest.Name}");
        }

        /// <summary>
        /// 城与城之间调动归属（对应 Open311 的 person_move / 调任）。
        ///
        /// 与 Enter 的区别：迁城一定会更换所属城，并触发旧城收尾（摘名册、太守重算）。
        /// 在籍武将跨势力或迁入无主城时销毁所在部队并按 #12 规则遣返（原属城 -> 主公城 -> 原地下野）。
        /// </summary>
        /// <param name="person">武将</param>
        /// <param name="city">目标据点</param>
        /// <param name="reason">变更原因</param>
        public static void MoveToCity(Person person, City city, PersonChangeReason reason = PersonChangeReason.Moved)
        {
            if (person == null || city == null || person.IsDead)
                return;

            City oldCity = person.BelongCity;

            // 【#12 跨势力迁城拦截】禁止"先下野再入敌城"凭空倒戈，销毁所属部队并按归属遣返
            if (person.BelongForce != null && person.BelongForce != city.BelongForce)
            {
                RepatriatePerson(person, person.CurrentCity ?? city, PersonChangeReason.ForceChanged);
                return;
            }

            // 无势力武将（在野 / 未发现）迁入无主城：维持在野迁址，不走 Enter 强行入籍
            if (city.BelongForce == null)
            {
                LeaveToWild(person, city, reason);
                return;
            }

            Enter(person, city, reason);

            if (oldCity != null && oldCity != city)
            {
                oldCity.RemovePerson(person);
                oldCity.RemoveWildPerson(person);
                oldCity.RemoveInvisiblePerson(person);
                oldCity.NeedUpdateLeader();
            }
        }

        /// <summary>
        /// 下野（对应 Open311 的 person_set_zaiya）。
        ///
        /// 完整事务：清命令 -> 摘部队 -> 清势力/军团 -> 改身份 -> 迁名册。
        /// 顺序与 Open311 一致（先摘归属再改身份），否则状态与归属会互相打架。
        /// </summary>
        /// <param name="person">武将</param>
        /// <param name="city">下野后所在据点了，null 表示原地不动</param>
        /// <param name="reason">变更原因</param>
        public static void LeaveToWild(Person person, City city = null, PersonChangeReason reason = PersonChangeReason.LeftToWild)
        {
            if (person == null || person.IsDead)
                return;

            // 【户口不变式】无主武将（在野 / 未发现）没有户口：
            // BelongCity 必须为空，位置只记在 CurrentCity，名册只挂 wildPersons / invisiblePersons。
            // 户口只在入仕/归顺（Enter / Recruit）时才建立，下野必须清空。
            City oldBelongCity = person.BelongCity;
            City oldCurrentCity = person.CurrentCity;
            City stayCity = city ?? oldCurrentCity ?? oldBelongCity;

            Corps formerCorps = person.BelongCorps;
            Force formerForce = person.BelongForce;
            bool wasPrisoner = person.IsPrisoner;

            // 1. 清命令（否则会残留"正在执行某工作"的脏标记，卡住城池策略）
            person.ClearMission();

            // 2. 摘除部队（必须经部队接口摘，直接置空会留下双向不一致）。
            //    随军俘虏必须走 RemoveCaptive，直接 RemovePerson 会触发"成员摘光即解散"分支。
            Troop troop = person.mBelongTroop;
            if (troop != null)
            {
                if (wasPrisoner && troop.captiveList.Contains(person))
                    troop.RemoveCaptive(person);
                else
                    troop.RemovePerson(person);
            }

            // 3. 让出职务。必须在改身份之前，因为 IsCommander / IsLeader 读的是 state。
            //    这里按"字段是否仍指向本人"判断，兼顾君主兼任都督 / 军师 / 太守指针残留的情形。
            if (formerForce != null && formerForce.mCounsellor == person)
                formerForce.ChangeCounsellor(null);

            if (formerCorps != null && (formerCorps.mComander == person || formerCorps.Comander == person.Id || formerCorps.playerCommanderId == person.Id))
            {
                formerCorps.mComander = null;
                formerCorps.Comander = 0;
                if (formerCorps.playerCommanderId == person.Id)
                    formerCorps.playerCommanderId = 0;
                formerCorps.NeedUpdateCommander();
            }
            if (oldBelongCity != null && oldBelongCity.Leader == person)
            {
                oldBelongCity.Leader = null;
                oldBelongCity.NeedUpdateLeader();
            }

            person.prisonTimer = 0;
            person.SetBonusDone(false);

            // 4. 摘除旧名册：所属城与所在城可能不同，四份名单（在籍/在野/未发现/俘虏）都要清。
            //    对不在名单里的对象 Remove 是空操作，因此全调不会误删他人。
            oldBelongCity?.RemovePerson(person);
            oldBelongCity?.RemoveWildPerson(person);
            oldBelongCity?.RemoveInvisiblePerson(person);
            oldBelongCity?.RemoveCaptive(person);
            if (oldCurrentCity != null && oldCurrentCity != oldBelongCity)
            {
                oldCurrentCity.RemovePerson(person);
                oldCurrentCity.RemoveWildPerson(person);
                oldCurrentCity.RemoveInvisiblePerson(person);
                oldCurrentCity.RemoveCaptive(person);
            }

            // 5. 清归属（对应 Open311 person_set_district_id(self, -1)）：
            //    军团与户口都置空，势力由军团派生自然清空。
            if (wasPrisoner)
                formerForce?.BeCaptiveList.Remove(person);
            person.BelongCorps = null;
            person.BelongCity = null;

            if (stayCity != null && person.CurrentCity != stayCity)
                person.ChangeCurrentCity(stayCity);

            // 6. 下野结算：忠诚 / 功绩 / 官职清零（与旧 Person.LeaveToWild 口径一致）
            person.loyalty = 0;
            person.merit = 0;
            Scenario scenario = Scenario.Cur;
            if (scenario != null && scenario.CommonData != null && scenario.CommonData.Officials != null)
                person.UpgradeOfficial(scenario.CommonData.Officials.Get(0));

            // 7. 改身份（此时 BelongCity 为空、CurrentCity 已是落点，RebuildRoster 会登记到正确的在野名册）
            SetState(person, PersonStateType.Unemployed, reason);

            // 8. 登记在野名册（AddWildPerson 内部保证同城去重、跨城唯一）
            if (stayCity != null)
                stayCity.AddWildPerson(person);
            else
                Sango.Log.Error($"@人才@<{person.Name}>下野失败:没有可挂靠的城市");

            // 9. 解除工作建筑占用
            person.workingBuilding = null;

            // 10. 太守重算
            oldBelongCity?.NeedUpdateLeader();

            Sango.Log.Info($"*[{reason}]{person.Name} 下野 -> {(stayCity != null ? stayCity.Name : "无城")}");
        }

        /// <summary>
        /// 被俘（对应 Open311 的 System::capture）。
        ///
        /// 保留原势力/军团（登用与释放判定要读），清部队与命令，改身份并进俘虏名册。
        /// </summary>
        /// <param name="person">被俘武将</param>
        /// <param name="city">关押据点</param>
        /// <param name="reason">变更原因</param>
        public static void ToCaptive(Person person, City city, PersonChangeReason reason = PersonChangeReason.Captured, Troop troop = null)
        {
            if (person == null || person.IsDead)
                return;
            if (city == null && troop == null)
            {
                Sango.Log.Error($"*收押失败：{person.Name} 没有关押城也没有关押部队");
                return;
            }

            // 势力尚存的君主不可收押（只能释放或斩首）。
            // 用 IsActiveGovernor 而不是 IsGovernor：势力已灭亡的君主下野后只是普通在野武将，
            // 可以被收押/招募；若只看 state，灭亡流程尚未跑到下野时会误拦。
            if (person.IsActiveGovernor)
            {
                Sango.Log.Error($"*拒绝收押君主 {person.Name}（势力尚存，只能被释放或斩首）");
                return;
            }

            person.OnWillBeCaptive();
            person.ClearMission();
            // 关押计时归零 —— 对齐 Open311 的 prison_timer_（入狱即 0，每月 +1）
            person.prisonTimer = 0;

            // 从原部队摘除必须经部队接口，直接置空会留下双向不一致。
            // 注意捕获者本身可能就是这支部队，摘完要重新挂回去，故这里排除 troop==oldTroop。
            //
            // 两种来源要分开处理：
            //   · 原来是随军俘虏（在 captiveList 里）→ RemoveCaptive；
            //   · 原来是部队成员（在 Leader/Member 里）→ RemovePerson。
            // 用 RemovePerson 摘俘虏会走"成员摘光 → 部队解散"的分支，把部队误销毁。
            Troop oldTroop = person.mBelongTroop;
            if (oldTroop != null && oldTroop != troop)
            {
                if (oldTroop.captiveList.Contains(person))
                    oldTroop.RemoveCaptive(person);
                else
                    oldTroop.RemovePerson(person);
            }

            Force oldForce = person.BelongForce;
            Corps oldCorps = person.BelongCorps;
            City oldCity = person.BelongCity;
            City oldCurrent = person.CurrentCity;

            if (oldForce != null && oldForce.mCounsellor == person)
                oldForce.ChangeCounsellor(null);
            if (oldCorps != null && (oldCorps.mComander == person || oldCorps.Comander == person.Id || oldCorps.playerCommanderId == person.Id))
            {
                oldCorps.mComander = null;
                oldCorps.Comander = 0;
                if (oldCorps.playerCommanderId == person.Id)
                    oldCorps.playerCommanderId = 0;
                oldCorps.NeedUpdateCommander();
            }
            if (oldCity != null && oldCity.Leader == person)
                oldCity.Leader = null;

            // 从原城与原所在城名册摘除（在籍/在野/未发现三份都要清）
            if (oldCity != null)
            {
                oldCity.RemovePerson(person);
                oldCity.RemoveWildPerson(person);
                oldCity.RemoveInvisiblePerson(person);
            }
            if (oldCurrent != null && oldCurrent != oldCity)
            {
                oldCurrent.RemovePerson(person);
                oldCurrent.RemoveWildPerson(person);
                oldCurrent.RemoveInvisiblePerson(person);
            }

            person.BelongCity = null;

            // 关押位置：部队内俘虏挂在部队上（随军移动），城内俘虏挂在城上
            if (troop != null)
            {
                person.mBelongTroop = troop;
                if (city != null && person.CurrentCity != city)
                    person.ChangeCurrentCity(city);
            }
            else if (person.CurrentCity != city)
            {
                person.ChangeCurrentCity(city);
            }

            // 先改身份，再登记名册，保证"名单里的人是俘虏状态"
            SetState(person, PersonStateType.Prisoner, reason);

            // 俘虏名册与势力俘虏索引（直接登记，避免与 City.AddCaptive / Troop.AddCaptive 互相调用成环）
            if (troop != null)
            {
                if (!troop.captiveList.Contains(person))
                    troop.captiveList.Add(person);
            }
            else if (!city.captiveList.Contains(person))
            {
                city.captiveList.Add(person);
            }

            if (person.BelongForce != null)
            {
                person.BelongForce.BeCaptiveList.Remove(person);
                person.BelongForce.BeCaptiveList.Add(person);
            }

            oldCity?.NeedUpdateLeader();
            city?.NeedUpdateLeader();

            Sango.Log.Info($"*[{reason}]{person.Name} 被俘 -> {(city != null ? city.Name : troop.Name)}");
        }

        /// <summary>
        /// 释放俘虏（对应 Open311 的 System::person_release，s11_sys_scen_person.cpp:2162-2191）。
        ///
        /// 【原版行为，两个分支】
        ///   · 原势力（former_force）仍存活 → 送回原势力的君主据点，身份转一般武将（Mibun_Ippan）；
        ///   · 原势力已灭亡 → person_set_zaiya：就地落野（在野）。
        /// 流放俘虏、逃脱、部队溃灭、城陷释放、外交交换俘虏全部走这一个入口，
        /// 所以这里**不能一律转在野** —— 那会让被放走的敌将凭空掉进在野池，
        /// 玩家看到的就是"抓捕的武将带回城再流放，人没回家却就地变在野，还能马上被登用"。
        /// </summary>
        /// <param name="person">武将</param>
        /// <param name="city">原势力已亡时的落野据点（null 表示就地）</param>
        /// <param name="reason">变更原因</param>
        public static void Release(Person person, City city, PersonChangeReason reason = PersonChangeReason.Released)
        {
            if (person == null || person.IsDead || !person.IsPrisoner)
                return;

            // 1. 摘关押位置：随军俘虏先从部队名册摘除，并把出发地对齐到部队当前位置
            Troop troop = person.mBelongTroop;
            City startCity = null;
            if (troop != null)
            {
                startCity = troop.CurrentCity;
                troop.captiveList.Remove(person);
                person.mBelongTroop = null;
                if (startCity != null && person.CurrentCity != startCity)
                    person.ChangeCurrentCity(startCity);
            }
            startCity = startCity ?? person.CurrentCity ?? city;

            person.CurrentCity?.RemoveCaptive(person);
            if (city != null && city != person.CurrentCity)
                city.RemoveCaptive(person);
            person.BelongForce?.BeCaptiveList.Remove(person);
            person.prisonTimer = 0;

            // 2. 原势力仍存活 → #10 保留关押城作为出发点，不瞬移 CurrentCity，改为挂返程按路程走回
            Force formerForce = person.BelongForce;
            Corps formerCorps = person.BelongCorps;
            if (formerForce != null && formerForce.IsAlive)
            {
                City home = null;
                if (formerCorps != null && formerCorps.IsAlive && !formerCorps.IsCaptainCorps)
                {
                    City corpsHome = formerCorps.GetReturnCity(startCity);
                    if (corpsHome != null && corpsHome.BelongForce == formerForce
                        && (startCity == null || IsCityReachable(startCity, corpsHome)))
                        home = corpsHome;
                }

                // 第一军团 / 支军团已无可用都市 → 回退到势力主公城（校验归属与路网可达）
                if (home == null)
                {
                    City capital = formerForce.CapitalCity;
                    if (capital != null && capital.BelongForce == formerForce)
                    {
                        if (startCity == null || IsCityReachable(startCity, capital))
                            home = capital;
                    }
                    else
                    {
                        home = FindReachableCityOfForce(formerForce, startCity);
                    }
                }

                if (home != null)
                {
                    person.ClearMission();
                    person.BelongCity = home;
                    person.BelongCorps = home.BelongCorps;

                    bool staysGovernor = person.IsGovernor && formerForce.mGovernor == person;
                    if (!staysGovernor)
                        SetState(person, PersonStateType.Normal, reason);

                    if (!home.allPersons.Contains(person))
                        home.AddPerson(person);

                    if (startCity != null && person.CurrentCity != startCity)
                        person.ChangeCurrentCity(startCity);

                    if (person.CurrentCity == null)
                        person.ChangeCurrentCity(home);
                    else if (person.CurrentCity != home)
                        person.SetMission(MissionType.PersonReturn, home);

                    home.NeedUpdateLeader();
                    Sango.Log.Info($"*[{reason}]{person.Name} 被释放，自 {startCity?.Name ?? "无"} 返程 {formerForce.Name} 的 {home.Name}");
                    return;
                }

                Sango.Log.Warning($"*[{reason}]{person.Name} 的原势力 {formerForce.Name} 没有可回的有效/可达据点，转为在野");
            }

            // 3. 原势力已灭亡 / 无有效可达据点 → 就地落野
            person.BelongCorps = null;
            person.BelongCity = null;
            LeaveToWild(person, startCity, reason);
        }

        /// <summary>
        /// 设置武将所属军团（对应 Open311 的 person_set_district_id）。
        ///
        /// 势力由军团派生：军团变化时同步 BelongForce，不单独赋值，避免两者分裂。
        /// </summary>
        /// <param name="person">武将</param>
        /// <param name="corps">目标军团</param>
        public static void SetCorps(Person person, Corps corps, bool fullTransaction = true)
        {
            if (person == null)
                return;

            if (person.BelongCorps == corps)
                return;

            Corps oldCorps = person.BelongCorps;

            // 原版 person_change_district：旧军团的都督若是本人，先卸任再换军团，
            // 否则会留下"都督字段指向已调离武将"的悬空引用
            if (fullTransaction && oldCorps != null && oldCorps.mComander == person)
            {
                person.SetStateNormal();
                oldCorps.mComander = null;
                oldCorps.Comander = 0;
                oldCorps.NeedUpdateCommander();
            }

            Force oldForce = oldCorps != null ? oldCorps.BelongForce : person.BelongForce;

            person.BelongCorps = corps;
            // BelongForce 派生自 BelongCorps

            // 巡检/批量修数据时只改字段，不做官职与身份的连带处理
            if (!fullTransaction)
                return;

            // 原版 person_change_district：旧势力解任军师身份
            // （old_force->dismiss_gunshi_id(self->get_id())）。
            // 不解会导致势力面板的军师指向一个已经不在本势力的人。
            if (oldForce != null && oldForce != person.BelongForce && oldForce.mCounsellor == person)
            {
                oldForce.Counsellor = 0;
                oldForce.mCounsellor = null;
                Sango.Log.Info($"*[人事]{person.Name} 离开 {oldForce.Name}，其军师职务已解除");
            }

            // 原版 person_change_district：记录"禁止仕官旧主"半年
            // （person_set_banned_kunshu(self, old_force->get_kunshu_id(), 6)）。
            // 防止"刚叛逃到敌方、下个月又被旧主登用回去"的来回横跳。
            if (oldForce != null && oldForce != person.BelongForce && oldForce.mGovernor != null)
            {
                person.BannedKunshuId = oldForce.mGovernor.Id;
                person.BanTimer = BanMonthsAfterLeavingForce;
            }

            // 原版 person_change_district：换军团清空官职（person_set_rank_id(RankId_None)）
            Scenario scenario = Scenario.Cur;
            if (scenario != null && scenario.CommonData != null && scenario.CommonData.Officials != null)
                person.UpgradeOfficial(scenario.CommonData.Officials.Get(0));

            // 在野 / 俘虏 / 未发现 被收编进军团 → 转一般武将
            if (person.IsWild || person.IsPrisoner || person.Invisible)
            {
                SetState(person, PersonStateType.Normal, PersonChangeReason.DistrictChanged);
            }
            // 太守留任判定：原身份是太守，但所属城已不在本军团 → 降为一般
            else if (person.IsLeader && (person.BelongCity == null || person.BelongCity.BelongCorps != corps))
            {
                SetState(person, PersonStateType.Normal, PersonChangeReason.DistrictChanged);
            }

            // 原版 person_change_district：进入新势力后按新君主重算忠诚
            // （person_reset_loyalty(self, new_force, false)）
            if (person.BelongForce != null)
                ResetLoyalty(person, person.BelongForce);
        }

        /// <summary>
        /// 按君主重算忠诚（对应 Open311 的 person_reset_loyalty，s11_sys_scen_person.cpp:1192-1239）。
        ///
        /// 原版分支（loyalty 内部上限 255，显示层才截断到 100）：
        ///   君主本人                → max(当前值, 250)
        ///   配偶 / 义兄弟           → max(当前值, 150)
        ///   亲爱                    → max(当前值, 120)
        ///   其余：100 + 君主魅力/14 - 相性距离*10/义理，厌恶 -20，血缘/同乡 +5，最后 min(n, 100)
        ///
        /// 关键点：**普通武将的上限仍然是 100**（原版 :1238 就是 min(n, 100)），
        /// 超过 100 的只有上述三类"死忠"。所以这三档必须按 250/150/120 写，
        /// 不能像旧实现那样统一按 100 制取满 —— 否则死忠与刚好 100 的普通武将在被离间后没有区别。
        ///
        /// 本项目没有"汉室观 / 出身地"字段，其余项保留：君主魅力决定基础值，
        /// 厌恶关系扣 20，亲爱关系走 120 档。
        /// </summary>
        /// <param name="person">武将</param>
        /// <param name="force">所属势力</param>
        public static void ResetLoyalty(Person person, Force force)
        {
            if (person == null || force == null || person.IsDead)
                return;

            Person governor = force.mGovernor;
            if (governor == null || governor == person || governor.IsDead)
                return;

            // 君主本人：原版 max(loyalty, 250)
            if (person.IsGovernor)
            {
                person.loyalty = System.Math.Max(person.loyalty, 250);
                return;
            }

            // 配偶 / 义兄弟：原版 max(loyalty, 150)（:1205-1209）
            if (person.IsSpouse(governor) || person.IsBrotherGroupmate(governor))
            {
                person.loyalty = System.Math.Max(person.loyalty, 150);
                return;
            }

            // 亲爱：原版 max(loyalty, 120)（:1210-1214），旧实现按 100 制取满，现对齐
            if (IsLikedBy(person, governor.Id))
            {
                person.loyalty = System.Math.Max(person.loyalty, 120);
                return;
            }

            // 基础值：君主魅力 / 14 + 100（魅力 99 → 107）
            int baseValue = 100 + governor.Glamour / 14;

            // 厌恶关系大幅扣减
            if (IsHatedBy(person, governor.Id))
                baseValue -= 20;

            // 普通武将上限就是 100（原版 :1238 set_loyalty(min(n, 100))），下限 10
            if (baseValue < 10)
                baseValue = 10;
            else if (baseValue > 100)
                baseValue = 100;

            person.loyalty = baseValue;
        }

        /// <summary>武将是否亲爱指定武将。</summary>
        /// <param name="person">武将</param>
        /// <param name="otherId">目标武将 Id</param>
        /// <returns>是否亲爱</returns>
        private static bool IsLikedBy(Person person, int otherId)
        {
            if (person.LikePersonListId == null)
                return false;
            for (int i = 0; i < person.LikePersonListId.Length; i++)
            {
                if (person.LikePersonListId[i] == otherId)
                    return true;
            }
            return false;
        }

        /// <summary>武将是否厌恶指定武将。</summary>
        /// <param name="person">武将</param>
        /// <param name="otherId">目标武将 Id</param>
        /// <returns>是否厌恶</returns>
        private static bool IsHatedBy(Person person, int otherId)
        {
            if (person.HatePersonListId == null)
                return false;
            for (int i = 0; i < person.HatePersonListId.Length; i++)
            {
                if (person.HatePersonListId[i] == otherId)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// 以所属城市为准，同步武将的势力与军团（对应 Open311 的"以城为准"纠正）。
        /// 这是消除"武将势力 != 所属城势力"这类脏数据的核心手段。
        /// </summary>
        /// <param name="person">武将</param>
        /// <returns>是否发生了修正</returns>
        public static bool SyncFromCity(Person person)
        {
            if (person == null || person.BelongCity == null)
                return false;

            // 俘虏保留原属国，不参与"以城为准"同步
            if (person.IsPrisoner)
                return false;

            City city = person.BelongCity;
            bool changed = false;

            if (person.BelongCorps != city.BelongCorps)
            {
                person.BelongCorps = city.BelongCorps;
                changed = true;
            }

            // 【锚点】势力由军团派生（Open311: Person::get_force_id = district_->force_），
            // 故只需保证军团一致，势力自动跟随，无需再单独校验/回写 BelongForce。
            return changed;
        }

        /// <summary>
        /// 判断武将是否确实"在城里待命"（对应 Open311 的 is_at_service）。
        /// 条件：不是部队成员、没有正在执行的任务、所在地就是所属城。
        /// </summary>
        /// <param name="person">武将</param>
        /// <returns>是否在城待命</returns>
        public static bool IsAtService(Person person)
        {
            if (person == null || person.IsDead)
                return false;
            if (person.mBelongTroop != null)
                return false;
            if (person.BelongCity == null)
                return false;
            return person.CurrentCity == person.BelongCity;
        }

        /// <summary>
        /// 按身份变化重建城市侧名册。
        /// 城市维护了 6 份名单（在籍/空闲/在野/未发现/俘虏/其它），
        /// 身份一变就必须把对应的人从旧名单挪到新名单。
        /// </summary>
        /// <param name="person">武将</param>
        /// <param name="oldState">旧身份</param>
        /// <param name="newState">新身份</param>
        private static void RebuildRoster(Person person, PersonStateType oldState, PersonStateType newState)
        {
            // 名册以"所属城"为登记口径（allPersons 就是按 BelongCity 收录的），
            // 不能用 CurrentCity：迁城过程中两者会短暂不同，用错会把脏数据写进旧城名册。
            City city = person.BelongCity ?? person.CurrentCity;
            if (city == null)
                return;

            bool wasInService = IsInServiceState(oldState);
            bool isInService = IsInServiceState(newState);

            // 在籍 <-> 非在籍：allPersons 名册增删。
            // 登记只在"身份已转入在籍 且 所属城已是本城"时进行：
            // 俘虏脱逃转一般武将的瞬间 BelongCity 还是 null，若此时登记，
            // 会把人错误地塞进关押城（即 oldCity）的在籍名单。
            if (wasInService && !isInService)
                city.RemovePerson(person);
            else if (!wasInService && isInService && person.BelongCity == city)
                city.AddPerson(person);

            // 在野名册
            if (newState == PersonStateType.Unemployed)
                city.AddWildPerson(person);
            else if (oldState == PersonStateType.Unemployed)
                city.RemoveWildPerson(person);

            // 未发现名册
            if (newState == PersonStateType.Invisible)
                city.AddInvisiblePerson(person);
            else if (oldState == PersonStateType.Invisible)
                city.RemoveInvisiblePerson(person);

            // 俘虏名册：随军俘虏仅挂在部队 captiveList，不重复塞入城市名册；
            // 直接操作 captiveList，避免触发 City.AddCaptive -> ToCaptive 递归重入。
            if (newState == PersonStateType.Prisoner)
            {
                if (person.mBelongTroop == null && !city.captiveList.Contains(person))
                    city.captiveList.Add(person);
            }
            else if (oldState == PersonStateType.Prisoner)
            {
                city.RemoveCaptive(person);
            }

            // 状态变化可能影响太守资格
            if (wasInService || isInService)
                city.NeedUpdateLeader();
        }

        /// <summary>
        /// 是否为"在籍"身份（君主/都督/太守/一般）。
        /// </summary>
        /// <param name="state">身份</param>
        /// <returns>是否在籍</returns>
        public static bool IsInServiceState(PersonStateType state)
        {
            return state == PersonStateType.Governor
                || state == PersonStateType.Commander
                || state == PersonStateType.Leader
                || state == PersonStateType.Normal;
        }
    }
}

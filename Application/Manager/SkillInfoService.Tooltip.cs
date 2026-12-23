using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace RSBot.Manager;

internal static partial class SkillInfoService
{
    private static readonly uint CodeAtt = Code("att");
    private static readonly uint CodeEfr = Code("efr");
    private static readonly uint CodeReqn = Code("reqn");
    private static readonly uint CodeReqc = Code("reqc");
    private static readonly uint CodeReqi = Code("reqi");
    private static readonly uint CodeSetv = Code("setv");
    private static readonly uint CodeGetv = Code("getv");
    private static readonly uint CodeRmut = Code("rmut");
    private static readonly uint CodeMc = Code("mc");
    private static readonly uint CodeDa = Code("da");
    private static readonly uint CodeCr = Code("cr");
    private static readonly uint CodeCk = Code("ck");
    private static readonly uint CodeRu = Code("ru");
    private static readonly uint CodeKb = Code("kb");
    private static readonly uint CodeKo = Code("ko");
    private static readonly uint CodeKdag = Code("lkag");
    private static readonly uint CodeDura = Code("dura");
    private static readonly uint CodeTnt2 = Code("tnt2");

    private static readonly Dictionary<uint, int> SkillParamValueCounts = new()
    {
        [1633839474u] = 2, // abir pAbir
        [1633840738u] = 1, // abnb pAbnb
        [1634165091u] = 2, // agac pAgac
        [1634493301u] = 1, // alcu pAlcu
        [24943u] = 0, // ao pAo
        [1634754933u] = 2, // apau pApau
        [1634759285u] = 2, // apru pApru
        [24946u] = 2, // ar pAr
        [1635017569u] = 2, // atca pAtca
        [6386804u] = 5, // att pAtt
        [1650619750u] = 0, // bbuf pBbuf
        [1650683508u] = 1, // bcnt pBcnt
        [1650946657u] = 2, // bgra pBgra
        [25196u] = 5, // bl pBl
        [1651270770u] = 4, // bldr pBldr
        [25202u] = 2, // br pBr
        [25205u] = 3, // bu pFireImbue
        [25441u] = 3, // ca pCa
        [1667326566u] = 1, // cabf pCabf
        [1667396966u] = 0, // cbuf pCbuf
        [1667785586u] = 1, // chcr pChcr
        [1667788905u] = 1, // chpi pChpi
        [1667789684u] = 1, // chst pChst
        [1667855977u] = 1, // civi pCivi
        [25451u] = 1, // ck pCk
        [1668113266u] = 1, // cmcr pCmcr
        [1668182893u] = 3, // cnsm pCnsm
        [25458u] = 2, // cr pCr
        [1668507760u] = 6, // cshp pCshp
        [1668508020u] = 4, // csit pCsit
        [1668509028u] = 4, // csmd pCsmd
        [1668509040u] = 6, // csmp pCsmp
        [1668509796u] = 4, // cspd pCspd
        [1668510578u] = 4, // cssr pCssr
        [1668511085u] = 1, // csum pCsum
        [1668641377u] = 1, // cura pCura
        [1668641388u] = 3, // curl pCurl
        [1668641396u] = 2, // curt pCurt
        [25697u] = 1, // da pDa
        [6578531u] = 1, // dac pDac
        [6578546u] = 2, // dar pDar
        [1684237680u] = 1, // dcmp pDcmp
        [1684238953u] = 1, // dcri pDcri
        [1684366960u] = 3, // defp pDefp
        [1684366962u] = 2, // defr pDefr
        [1684499824u] = 1, // dgmp pDgmp
        [1684891506u] = 4, // dmgr pDmgr
        [1684891508u] = 2, // dmgt pDmgt
        [25710u] = 4, // dn pDn
        [1685217586u] = 1, // dra2 pDra2
        [6582901u] = 2, // dru pDru
        [1685222706u] = 2, // dru2 pDru2
        [25715u] = 4, // ds pDs
        [1685287020u] = 2, // dspl pDspl
        [1685352052u] = 2, // dtnt pDtnt
        [6583412u] = 2, // dtt pDtt
        [1685353584u] = 2, // dttp pDttp
        [1685418593u] = 1, // dura pDura
        [1701213281u] = 0, // efta pEfta
        [25970u] = 2, // er pEr
        [25971u] = 3, // es pLightningImbue
        [1702062192u] = 0, // eshp pEshp
        [1702062196u] = 2, // esht pEsht
        [1702391913u] = 2, // expi pExpi
        [1702391925u] = 2, // expu pExpu
        [26210u] = 2, // fb pColdImbue2
        [26213u] = 3, // fe pFe
        [1718187120u] = 1, // fitp pFitp
        [26234u] = 2, // fz pColdImbue1
        [6775922u] = 1, // gdr pGdr
        [1751474540u] = 4, // heal pHeal
        [1751477298u] = 4, // hel2 pHel2
        [1751737445u] = 3, // hide pHide
        [1751741549u] = 0, // hitm pHitm
        [1752069232u] = 0, // hntp pHntp
        [6844521u] = 2, // hpi pHpi
        [26738u] = 2, // hr pHr
        [1752396850u] = 1, // hst2 pHst2
        [1752396851u] = 1, // hst3 pHst3
        [1752396901u] = 1, // hste pHste
        [1752656242u] = 1, // hwir pHwir
        [1752656244u] = 1, // hwit pHwit
        [1768186989u] = 1, // iddm pIddm
        [1768846441u] = 2, // inti pInti
        [1769105251u] = 2, // irgc pIrgc
        [1769433977u] = 0, // iwky pIwky
        [1785684595u] = 1, // jobs pJobs
        [27490u] = 2, // kb pKb
        [27503u] = 2, // ko pKo
        [1818653556u] = 1, // lfst pLfst
        [1818976615u] = 2, // lkag pLkag
        [1818977136u] = 1, // lkcp pLkcp
        [1818977380u] = 1, // lkdd pLkdd
        [1818977384u] = 3, // lkdh pLkdh
        [1818977394u] = 3, // lkdr pLkdr
        [1818981170u] = 0, // lks2 pLks2
        [1819175795u] = 4, // lnks pLnks
        [1819632491u] = 1, // luck pLuck
        [28003u] = 2, // mc pMc
        [1835229552u] = 2, // mcap pMcap
        [7171949u] = 4, // mom pMom
        [7172201u] = 2, // mpi pMpi
        [1836278627u] = 1, // mscc pMscc
        [1836278632u] = 2, // msch pMsch
        [1836280164u] = 1, // msid pMsid
        [7172978u] = 2, // msr pMsr
        [1836282979u] = 1, // mstc pMstc
        [1836541044u] = 1, // mwdt pMwdt
        [1836542056u] = 1, // mwhh pMwhh
        [1836542067u] = 1, // mwhs pMwhs
        [1836543336u] = 1, // mwmh pMwmh
        [1836545140u] = 1, // mwtt pMwtt
        [28025u] = 4, // my pMy
        [1851946342u] = 0, // nbuf pNbuf
        [7236966u] = 0, // nmf pNmf
        [7236968u] = 0, // nmh pNmh
        [1868849522u] = 2, // odar pOdar
        [1869506150u] = 2, // onff pOnff
        [1870031922u] = 1, // ovl2 pOvl2
        [7364975u] = 1, // pao pPao
        [1885561973u] = 2, // pcdu pPcdu
        [1885562994u] = 1, // pchr pPchr
        [1885629746u] = 1, // pdm2 pPdm2
        [1885629799u] = 1, // pdmg pPdmg
        [1885892657u] = 0, // php1 pPhp1
        [1886155570u] = 4, // pls2 pPls2
        [1886217319u] = 4, // pmdg pPmdg
        [1886217328u] = 4, // pmdp pPmdp
        [1886218352u] = 4, // pmhp pPmhp
        [1886219632u] = 4, // pmmp pPmmp
        [1886220337u] = 0, // pmp1 pPmp1
        [1886350433u] = 2, // pola pPola
        [28787u] = 3, // ps pPs
        [1886743667u] = 1, // puls pPuls
        [28791u] = 4, // pw pPw
        [1886872692u] = 1, // pwdt pPwdt
        [1886876788u] = 1, // pwtt pPwtt
        [1902474100u] = 4, // qest pQest
        [1919120754u] = 1, // rcur pRcur
        [1919246700u] = 3, // real pReal
        [1919246708u] = 2, // reat pReat
        [1919250785u] = 1, // reqa pReqa
        [1919250787u] = 1, // reqc pReqc
        [1919250798u] = 0, // reqn pReqn
        [1919251317u] = 2, // resu pResu
        [1919447669u] = 2, // rhru pRhru
        [1919776116u] = 1, // rmut pRmut
        [1919970164u] = 0, // rpkt pRpkt
        [1920164199u] = 0, // rsag pRsag
        [29300u] = 3, // rt pRt
        [29301u] = 1, // ru pRu
        [1935765619u] = 2, // saps pSaps
        [1935895667u] = 1, // scls pScls
        [29541u] = 3, // se pSe
        [7564131u] = 3, // skc pSkc
        [29548u] = 3, // sl pSl
        [1936483171u] = 0, // slcc pSlcc
        [1936548195u] = 2, // smac pSmac
        [1936745569u] = 2, // spda pSpda
        [7565417u] = 1, // spi pSpi
        [1936945013u] = -1, // ssou pSsou
        [1936946292u] = -1, // sstt pSstt
        [29556u] = 3, // st pSt
        [1937010291u] = 3, // stns pStns
        [1937011305u] = 2, // stri pStri
        [1937075565u] = 5, // summ pSumm
        [1952542324u] = 2, // tant pTant
        [29794u] = 4, // tb pTb
        [1952673124u] = 2, // tcmd pTcmd
        [1952674915u] = 0, // tctc pTctc
        [1952803890u] = 2, // tel2 pTel2
        [1952803891u] = 2, // tel3 pTel3
        [1952803892u] = 2, // tel4 pTel4
        [1952803941u] = 2, // tele pTele
        [1952805476u] = 1, // terd pTerd
        [1953000548u] = 1, // thld pThld
        [1953002084u] = 1, // thrd pThrd
        [1953198963u] = 1, // tkss pTkss
        [1953395762u] = 2, // tnt2 pTnt2
        [1953522020u] = 1, // tpad pTpad
        [1953522788u] = 1, // tpdd pTpdd
        [1953653102u] = 2, // tran pTran
        [1953653104u] = 0, // trap pTrap
        [31330u] = 2, // zb pZb
    };

    private static uint Code(string value)
    {
        uint code = 0;
        foreach (var ch in value)
            code = (code << 8) | ch;
        return code;
    }

    private static string BuildClientSkillTooltip(string profile, SkillRecord skill, Func<uint, SkillRecord> loadSkill)
    {
        if (skill == null)
            return string.Empty;
        var ctx = new SkillTooltipContext(profile);
        var ps = SkillParams.Parse(skill.Params);
        var sb = new StringBuilder();

        var displayName = ResolveSkillDisplayText(profile, skill.UI_SkillName);
        if (string.IsNullOrWhiteSpace(displayName))
            displayName = skill.Basic_Name;
        if (string.IsNullOrWhiteSpace(displayName))
            displayName = skill.Basic_Code ?? $"Skill #{skill.ID}";
        if (IsNoLevelSkill(skill.UI_SkillName))
            sb.Append(displayName);
        else
            sb.Append(displayName)
                .Append(' ')
                .Append(ctx.Text("UIIT_STT_LEVEL_LV"))
                .Append(' ')
                .Append(skill.Basic_Level);
        sb.Append('\n');
        sb.Append(skill.Basic_Activity != 0 ? ctx.Text("PARAM_ACTIVE_SKILL") : ctx.Text("PARAM_PASSIVE_SKILL"));
        sb.Append('\n');

        ctx.AppendRequirements(sb, skill, ps);

        var description = ResolveSkillDisplayText(profile, skill.UI_SkillToolTip_Desc);
        if (!string.IsNullOrWhiteSpace(description))
            sb.Append(description).Append('\n');

        var effects = ctx.BuildEffect(skill, ps, loadSkill);
        if (!string.IsNullOrWhiteSpace(effects))
            sb.Append(effects);
        return sb.ToString().TrimEnd();
    }

    private static bool IsNoLevelSkill(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
            return false;
        switch (key)
        {
            case "SN_SKILL_ASSAULTING_SOILDER":
            case "SN_SKILL_ELITE_ASSAULTING_SOILDER":
            case "SN_SKILL_CENTURION":
            case "SN_SKILL_ASSAULTING_LEADER":
            case "SN_SKILL_ELITE_IMPERIAL_GUARD":
            case "SN_SKILL_COMBAT_COMMANDER":
            case "SN_SKILL_MALL_PET_SKILL_COLD":
            case "SN_SKILL_MALL_PET_SKILL_FIRE":
            case "SN_SKILL_MALL_PET_SKILL_LIGHTNING":
            case "SN_SKILL_MALL_PET_WATCH_CHULHYEN":
            case "SN_SKILL_MALL_PET_WATCH_AGOL":
            case "SN_SKILL_MALL_PET_GROWTH_POTION":
                return true;
            default:
                return false;
        }
    }

    private static string ResolveSkillDisplayText(string profile, string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;
        var trimmed = value.Trim();
        if (string.Equals(trimmed, "xxx", StringComparison.OrdinalIgnoreCase))
            return string.Empty;
        if (trimmed.StartsWith("<sml2>", StringComparison.OrdinalIgnoreCase))
            return trimmed;
        var resolved = ItemReferenceService.GetText(profile, trimmed);
        if (string.IsNullOrWhiteSpace(resolved))
            return IsTextKey(trimmed) ? string.Empty : trimmed;
        if (string.Equals(resolved.Trim(), "xxx", StringComparison.OrdinalIgnoreCase))
            return string.Empty;
        if (string.Equals(resolved.Trim(), trimmed, StringComparison.OrdinalIgnoreCase))
            return IsTextKey(trimmed) ? string.Empty : resolved;
        return resolved;
    }

    private static bool IsTextKey(string value)
    {
        if (string.IsNullOrEmpty(value))
            return false;
        foreach (var ch in value)
            if (!(char.IsUpper(ch) || char.IsDigit(ch) || ch == '_'))
                return false;
        return value.Length > 2;
    }

    private sealed class SkillTooltipContext
    {
        private readonly string _profile;
        private readonly Dictionary<string, string> _textCache = new(StringComparer.OrdinalIgnoreCase);

        public SkillTooltipContext(string profile)
        {
            _profile = profile;
        }

        public string Text(string key)
        {
            if (string.IsNullOrWhiteSpace(key))
                return string.Empty;
            if (_textCache.TryGetValue(key, out var cached))
                return cached;
            var resolved = ItemReferenceService.GetText(_profile, key);
            if (string.IsNullOrWhiteSpace(resolved))
                resolved = key;
            _textCache[key] = resolved;
            return resolved;
        }

        private static string Fmt(string format, params object[] args)
        {
            if (string.IsNullOrEmpty(format))
                return string.Empty;
            var sb = new StringBuilder(format.Length + 32);
            var argIndex = 0;
            for (var i = 0; i < format.Length; i++)
            {
                var ch = format[i];
                if (ch != '%' || i + 1 >= format.Length)
                {
                    sb.Append(ch);
                    continue;
                }
                if (format[i + 1] == '%')
                {
                    sb.Append('%');
                    i++;
                    continue;
                }
                var start = i;
                i++;
                var left = false;
                while (
                    i < format.Length
                    && (
                        format[i] == '-' || format[i] == '+' || format[i] == ' ' || format[i] == '#' || format[i] == '0'
                    )
                )
                {
                    if (format[i] == '-')
                        left = true;
                    i++;
                }
                var widthStart = i;
                while (i < format.Length && char.IsDigit(format[i]))
                    i++;
                var width =
                    widthStart < i && int.TryParse(format.Substring(widthStart, i - widthStart), out var w) ? w : 0;
                var precision = -1;
                if (i < format.Length && format[i] == '.')
                {
                    i++;
                    var precisionStart = i;
                    while (i < format.Length && char.IsDigit(format[i]))
                        i++;
                    if (
                        precisionStart < i
                        && int.TryParse(format.Substring(precisionStart, i - precisionStart), out var p)
                    )
                        precision = p;
                }
                if (i >= format.Length)
                {
                    sb.Append(format, start, format.Length - start);
                    break;
                }
                var spec = format[i];
                var arg = argIndex < args.Length ? args[argIndex++] : null;
                string value;
                switch (spec)
                {
                    case 's':
                        value = arg?.ToString() ?? string.Empty;
                        break;
                    case 'd':
                    case 'i':
                    case 'u':
                        value = Convert
                            .ToInt64(arg ?? 0, CultureInfo.InvariantCulture)
                            .ToString(CultureInfo.InvariantCulture);
                        break;
                    case 'f':
                    {
                        var d = Convert.ToDouble(arg ?? 0, CultureInfo.InvariantCulture);
                        value =
                            precision >= 0
                                ? d.ToString(
                                    "F" + precision.ToString(CultureInfo.InvariantCulture),
                                    CultureInfo.InvariantCulture
                                )
                                : d.ToString(CultureInfo.InvariantCulture);
                        break;
                    }
                    default:
                        value = arg?.ToString() ?? string.Empty;
                        break;
                }
                if (width > value.Length)
                    value = left ? value.PadRight(width) : value.PadLeft(width);
                sb.Append(value);
            }
            return sb.ToString();
        }

        private static void AppendLine(StringBuilder sb, string line)
        {
            sb.Append(line).Append('\n');
        }

        private static string WeaponTypeKey(int weaponType)
        {
            switch (weaponType)
            {
                case 2:
                    return "PARAM_WEAPON_SWORD";
                case 3:
                    return "PARAM_WEAPON_BLADE";
                case 4:
                    return "PARAM_WEAPON_SPEAR";
                case 5:
                    return "PARAM_WEAPON_TBLADE";
                case 6:
                    return "PARAM_WEAPON_BOW";
                case 7:
                    return "UIO_NEWCHAR_STT_EU_ONEHANDSWORD";
                case 8:
                    return "UIO_NEWCHAR_STT_EU_TWOHANDSWORD";
                case 9:
                    return "UIO_NEWCHAR_STT_EU_DUELAXE";
                case 10:
                    return "UIO_NEWCHAR_STT_EU_DARKSTAFF";
                case 11:
                    return "UIO_NEWCHAR_STT_EU_TWOHANDSTAFF";
                case 12:
                    return "UIO_NEWCHAR_STT_EU_CROSSBOW";
                case 13:
                    return "UIO_NEWCHAR_STT_EU_DAGGER";
                case 14:
                    return "UIO_NEWCHAR_STT_EU_HARP";
                case 15:
                    return "UIO_NEWCHAR_STT_EU_ONEHANDSTAFF";
                default:
                    return null;
            }
        }

        public void AppendRequirements(StringBuilder sb, SkillRecord skill, SkillParams ps)
        {
            if (skill.Consume_HP > 0)
                AppendLine(sb, Fmt(Text("PARAM_REQ_HP"), skill.Consume_HP));
            if (skill.Consume_MP > 0)
                AppendLine(sb, Fmt(Text("PARAM_REQ_MP"), skill.Consume_MP));
            if (skill.Consume_HPRatio != 0)
                AppendLine(sb, Fmt(Text("PARAM_REQ_HP_RATIO"), skill.Consume_HPRatio));
            if (skill.Consume_MPRatio != 0)
                AppendLine(sb, Fmt(Text("PARAM_REQ_MP_RATIO"), skill.Consume_MPRatio));

            if (skill.ReqCast_Weapon1 != 255)
            {
                var key1 = WeaponTypeKey(skill.ReqCast_Weapon1);
                var weapon1 = key1 != null ? Text(key1) : string.Empty;
                if (skill.ReqCast_Weapon2 == 255)
                {
                    AppendLine(sb, $"{Text("PARAM_REQ_WEAPON_TYPE")}: {weapon1}");
                }
                else
                {
                    var key2 = WeaponTypeKey(skill.ReqCast_Weapon2);
                    var weapon2 = key2 != null ? Text(key2) : string.Empty;
                    AppendLine(sb, $"{Text("PARAM_REQ_WEAPON_TYPE")}: {weapon1}, {weapon2}");
                }
            }

            var reqiRows = ps.All(CodeReqi);
            if (reqiRows.Count == 0)
                return;
            var header = ps.Has(CodeReqn) ? Text("UIIT_STT_EU_ESSENTIAL_ITEM") : Text("UIIT_STT_EU_REQUIRE_ITEM");
            var items = new StringBuilder();
            var itemKind = 0; // 1 weapon, 2 armor, 3 shield, 4 accessory
            foreach (var row in reqiRows)
            {
                if (row == null || row.Length < 2)
                    continue;
                var type3 = row[0];
                var type4 = row[1];
                if (items.Length > 0)
                    items.Append(", ");
                string kindKey = null;
                switch (type3)
                {
                    case 1:
                        kindKey = "UIO_NEWCHAR_STT_CLOTHES";
                        itemKind = 2;
                        break;
                    case 2:
                        kindKey = "UIO_NEWCHAR_STT_LIGHT_ARMOR";
                        itemKind = 2;
                        break;
                    case 3:
                        kindKey = "UIO_NEWCHAR_STT_HEAVY_ARMOR";
                        itemKind = 2;
                        break;
                    case 4:
                        kindKey = "SN_TAB_SHIELD";
                        itemKind = 3;
                        break;
                    case 5:
                        kindKey = "UIIT_CTL_WNETWORK_CH_ACCESSORY";
                        itemKind = 4;
                        break;
                    case 6:
                        kindKey = "SN_TAB_WEAPON";
                        itemKind = 1;
                        break;
                    case 9:
                        kindKey = "UIO_NEWCHAR_STT_EU_ROBE";
                        itemKind = 2;
                        break;
                    case 10:
                        kindKey = "UIO_NEWCHAR_STT_EU_LIGHT_ARMOR";
                        itemKind = 2;
                        break;
                    case 11:
                        kindKey = "UIO_NEWCHAR_STT_EU_HEAVY_ARMOR";
                        itemKind = 2;
                        break;
                    case 12:
                        kindKey = "UIIT_CTL_WNETWORK_EU_ACCESSORY";
                        itemKind = 4;
                        break;
                }
                if (kindKey != null && type4 == 0)
                    items.Append(Text(kindKey));
                if (type4 == 0)
                    continue;
                if (itemKind == 1)
                {
                    var wk = WeaponTypeKey(type4);
                    if (wk != null)
                        items.Append(Text(wk));
                }
                else if (itemKind == 3 && (type4 == 1 || type4 == 2))
                {
                    items.Append(Text("UIIT_STT_SHIELD"));
                }
            }
            if (items.Length > 0)
                AppendLine(sb, $"{header}: {items}");
        }

        public string BuildEffect(SkillRecord skill, SkillParams ps, Func<uint, SkillRecord> loadSkill)
        {
            var sb = new StringBuilder();
            if (skill.Basic_ChainCode == 0)
            {
                AppendEffectDescription(sb, skill, ps, false);
                var rmut = ps.First(CodeRmut);
                if (rmut != null && rmut.Length > 0 && rmut[0] != 0 && loadSkill != null)
                {
                    var related = loadSkill((uint)rmut[0]);
                    if (related != null)
                        AppendEffectDescription(sb, related, SkillParams.Parse(related.Params), false);
                }
                return sb.ToString();
            }

            var ratioSum = 0;
            var minSum = 0;
            var maxSum = 0;
            var levelCount = 0;
            var hitCount = 0;
            var hitMaximum = false;
            int[] attack = null;
            SkillRecord last = skill;
            SkillParams lastPs = ps;
            var accumulator = new AccumulatedEffects();
            var cur = skill;
            var curPs = ps;
            var guard = 0;
            while (cur != null && guard++ < 64)
            {
                last = cur;
                lastPs = curPs;
                var att = curPs.First(CodeAtt);
                if (att == null || att.Length < 4)
                    break;
                attack = att;
                ratioSum += att[1];
                minSum += att[2];
                maxSum += att[3];
                levelCount++;
                if (ps.Has(CodeMc))
                {
                    var mc = curPs.First(CodeMc);
                    if (mc != null && mc.Length > 1)
                    {
                        if (curPs.Has(CodeKb) || curPs.Has(CodeKo))
                            hitMaximum = true;
                        hitCount += mc[1];
                    }
                }
                else
                {
                    hitCount++;
                }
                accumulator.Accumulate(curPs);
                if (cur.Basic_ChainCode == 0)
                    break;
                if (loadSkill == null)
                    break;
                cur = loadSkill(cur.Basic_ChainCode);
                curPs = cur != null ? SkillParams.Parse(cur.Params) : null;
            }
            if (attack != null && levelCount > 0)
            {
                var attackKey =
                    (attack[0] & 4) != 0 ? "PARAM_PA"
                    : (attack[0] & 8) != 0 ? "PARAM_MA"
                    : null;
                if (attackKey != null)
                {
                    AppendLine(
                        sb,
                        Fmt(
                            "%s %d~%d (%d%%)",
                            Text(attackKey),
                            minSum / levelCount,
                            maxSum / levelCount,
                            ratioSum / levelCount
                        )
                    );
                }
            }
            accumulator.Append(this, sb);
            if (hitCount > 0)
            {
                if (hitMaximum)
                    AppendLine(
                        sb,
                        Fmt("%s %s %d%s", Text("PARAM_MAX"), Text("PARAM_MC_COUNT"), hitCount, Text("UIIT_STT_COUNT"))
                    );
                else
                    AppendLine(sb, Fmt("%s %d%s", Text("PARAM_MC_COUNT"), hitCount, Text("UIIT_STT_COUNT")));
            }
            var lastArea = lastPs.Area(1);
            var lastAreaName = last?.UI_SkillName ?? string.Empty;
            if (
                lastArea != null
                && !(
                    lastArea.Length > 0
                    && lastArea[0] == 3
                    && (
                        lastAreaName == "SN_SKILL_EU_WIZARD_FIREA_TRAP_A"
                        || lastAreaName == "SN_SKILL_EU_WIZARD_FIREA_TRAP_B"
                    )
                )
            )
            {
                if (TryFormatAreaLine(lastArea, out var areaLine))
                    AppendLine(sb, areaLine);
            }
            var damage = lastPs.First(CodeDa);
            if (damage != null && damage.Length > 0 && damage[0] != 100)
            {
                var line = Fmt("%s %d%% %s", Text("PARAM_DA"), damage[0] - 100, Text("PARAM_INCREASE"));
                var reqc = ps.First(CodeReqc);
                if (reqc != null && reqc.Length > 0 && reqc[0] != 0)
                    line += Text("PARAM_SKILL_ABILITY_NST");
                AppendLine(sb, line);
            }
            var critical = lastPs.First(CodeCr);
            if (critical != null)
            {
                if (critical.Length > 0 && critical[0] != 0)
                    AppendLine(sb, Fmt("%s %d %s", Text("PARAM_CRITICAL"), critical[0], Text("PARAM_INCREASE")));
                if (critical.Length > 1 && critical[1] != 0)
                    AppendLine(sb, Fmt("%s %d%% %s", Text("PARAM_CRITICAL"), critical[1], Text("PARAM_INCREASE")));
            }
            var lastTaunt = lastPs.First(CodeTnt2);
            var taunt = ps.First(CodeTnt2);
            if (lastTaunt != null && taunt != null)
            {
                if (taunt.Length > 0 && taunt[0] != 0)
                    AppendLine(sb, Fmt("%s %d", Text("UIIT_STT_EU_TAUNT"), taunt[0]));
                if (taunt.Length > 1 && taunt[1] != 0)
                    AppendLine(sb, Fmt("%s %d%% %s", Text("PARAM_AGGRO"), taunt[1], Text("PARAM_INCREASE")));
            }
            return sb.ToString();
        }

        private void AppendEffectDescription(StringBuilder sb, SkillRecord skill, SkillParams ps, bool extended)
        {
            AppendCombatEffectLines(sb, ps);
            AppendAreaLines(sb, ps, skill);
            AppendSupportEffectLines(sb, ps);
            AppendStateEffectLines(sb, ps);
            AppendLinkEffectLines(sb, ps, extended);
            AppendRecoveryEffectLines(sb, ps);
            AppendItemEffectLines(sb, ps);
            AppendCureEffectLines(sb, ps);
        }

        private void AppendStats(StringBuilder sb, string format, string key, int value, string suffixKey)
        {
            AppendLine(sb, Fmt(format, Text(key), value, Text(suffixKey)));
        }

        private void AppendFlatAndRatio(
            StringBuilder sb,
            int[] values,
            string flatKey,
            string ratioKey,
            string suffixKey
        )
        {
            if (values == null || values.Length < 2)
                return;
            if (values[0] != 0)
                AppendLine(sb, Fmt("%s %d %s", Text(flatKey), values[0], Text(suffixKey)));
            if (values[1] != 0)
                AppendLine(sb, Fmt("%s %d%% %s", Text(ratioKey), values[1], Text(suffixKey)));
        }

        private void AppendPhysicalMagical(StringBuilder sb, string format, int[] values, string suffixKey)
        {
            if (values == null || values.Length < 2)
                return;
            if ((values[0] & 4) != 0)
                AppendLine(sb, Fmt(format, Text("UIIT_STT_PHY_DAMAGE"), values[1], Text(suffixKey)));
            if ((values[0] & 8) != 0)
                AppendLine(sb, Fmt(format, Text("UIIT_STT_MAG_DAMAGE"), values[1], Text(suffixKey)));
        }

        private void AppendCombatEffectLines(StringBuilder sb, SkillParams ps)
        {
            var dura = ps.First(Code("dura"));
            if (dura != null && dura.Length > 0)
            {
                var duration = unchecked((uint)dura[0]);
                if (duration < 10000)
                    AppendLine(sb, Fmt("%s %.1f %s", Text("PARAM_DURA"), duration / 1000.0, Text("PARAM_SECOND")));
                else if (duration <= 86400000)
                    AppendLine(sb, Fmt("%s %d %s", Text("PARAM_DURA"), duration / 1000, Text("PARAM_SECOND")));
                else
                    AppendLine(sb, Fmt("%s %d%s", Text("PARAM_DURA"), duration / 1000 / 86400, Text("PARAM_DAY")));
            }
            var lnks = ps.First(Code("lnks"));
            if (lnks != null)
            {
                if (lnks.Length > 1 && lnks[1] != 0)
                    AppendLine(
                        sb,
                        Fmt("%s %d%s", Text("UIIT_STT_EU_LINK_INTERVAL"), lnks[1] / 10, Text("UIIT_STT_DISTANCE_UNIT"))
                    );
                if (lnks.Length > 2 && lnks[2] != 0)
                    AppendLine(sb, Fmt("%s %d", Text("UIIT_STT_EU_LINK_AMOUNT"), lnks[2]));
            }
            var att = ps.First(CodeAtt);
            if (att != null && att.Length >= 4 && att[2] != 0 && att[3] != 0)
            {
                if ((att[0] & 4) != 0)
                    AppendLine(sb, Fmt("%s %d~%d (%d%%)", Text("PARAM_PA"), att[2], att[3], att[1]));
                else if ((att[0] & 8) != 0)
                    AppendLine(sb, Fmt("%s %d~%d (%d%%)", Text("PARAM_MA"), att[2], att[3], att[1]));
            }
            var ko = ps.First(CodeKo);
            if (ko != null && ko.Length > 1)
                AppendLine(sb, Fmt("%s %d%%(%s %d)", Text("PARAM_KO"), ko[1], Text("UIIT_STT_LEVEL_LV"), ko[0]));
            var da = ps.First(CodeDa);
            if (da != null && da.Length > 0 && da[0] != 100)
            {
                var line = Fmt("%s %d%% %s", Text("PARAM_DA"), da[0] - 100, Text("PARAM_INCREASE"));
                var reqc = ps.First(CodeReqc);
                if (reqc != null && reqc.Length > 0 && reqc[0] != 0)
                    line += Text("PARAM_SKILL_ABILITY_NST");
                AppendLine(sb, line);
            }
            var cr = ps.First(CodeCr);
            if (cr != null)
                AppendFlatAndRatio(sb, cr, "PARAM_CRITICAL", "PARAM_CRITICAL", "PARAM_INCREASE");
            var ck = ps.First(CodeCk);
            if (ck != null && ck.Length > 0)
                AppendLine(sb, Fmt("%s %d%%", Text("PARAM_CK"), ck[0]));
            var ru = ps.First(CodeRu);
            if (ru != null && ru.Length > 0)
                AppendLine(sb, Fmt("%s %.1fm %s", Text("PARAM_RU"), ru[0] / 10.0, Text("PARAM_INCREASE")));
            var kb = ps.First(CodeKb);
            if (kb != null && kb.Length > 0)
                AppendLine(sb, Fmt("%s %d%%", Text("PARAM_KB"), kb[0]));
            var defp = ps.First(Code("defp"));
            if (defp != null)
            {
                if (defp.Length > 0 && defp[0] != 0)
                    AppendLine(sb, Fmt("%s %d %s", Text("PARAM_PD"), defp[0], Text("PARAM_INCREASE")));
                if (defp.Length > 1 && defp[1] != 0)
                    AppendLine(sb, Fmt("%s %d %s", Text("PARAM_MD"), defp[1], Text("PARAM_INCREASE")));
                if (defp.Length > 2 && defp[2] != 0)
                    AppendLine(sb, Fmt(Text("UIIT_STT_EU_PSKILL_LIMIT_APPLY"), defp[2]));
            }
            var defr = ps.First(Code("defr"));
            if (defr != null)
            {
                if (defr.Length > 0 && defr[0] != 0)
                    AppendLine(sb, Fmt("%s %d%% %s", Text("PARAM_PD"), defr[0], Text("PARAM_INCREASE")));
                if (defr.Length > 1 && defr[1] != 0)
                    AppendLine(sb, Fmt("%s %d%% %s", Text("PARAM_MD"), defr[1], Text("PARAM_INCREASE")));
            }
            var ar = ps.First(Code("ar"));
            if (ar != null)
            {
                if (ar.Length > 0 && ar[0] != 0)
                    AppendLine(sb, Fmt("%s %d %s", Text("PARAM_PR"), ar[0], Text("PARAM_INCREASE")));
                if (ar.Length > 1 && ar[1] != 0)
                    AppendLine(sb, Fmt("%s %d %s", Text("PARAM_MR"), ar[1], Text("PARAM_INCREASE")));
            }
            var dar = ps.First(Code("dar"));
            if (dar != null && dar.Length > 1)
            {
                if ((dar[0] & 4) != 0)
                    AppendLine(sb, Fmt("%s %s %d", Text("UIIT_STT_PHY_DAMAGE"), Text("PARAM_DECREASE_RATIO"), dar[1]));
                if ((dar[0] & 8) != 0)
                    AppendLine(sb, Fmt("%s %s %d", Text("UIIT_STT_MAG_DAMAGE"), Text("PARAM_DECREASE_RATIO"), dar[1]));
            }
            var odar = ps.First(Code("odar"));
            if (odar != null)
                AppendPhysicalMagical(sb, "%s %d%% %s", odar, "PARAM_ABSORB");
            var dru = ps.First(Code("dru"));
            if (dru != null)
            {
                if (dru.Length > 0 && dru[0] != 0)
                    AppendLine(sb, Fmt("%s %d%% %s", Text("UIIT_STT_PHY_DAMAGE"), dru[0], Text("PARAM_INCREASE")));
                if (dru.Length > 1 && dru[1] != 0)
                    AppendLine(sb, Fmt("%s %d%% %s", Text("UIIT_STT_MAG_DAMAGE"), dru[1], Text("PARAM_INCREASE")));
            }
            var br = ps.First(Code("br"));
            if (br != null && br.Length > 1 && br[1] != 0)
                AppendLine(sb, Fmt("%s %d%% %s", Text("PARAM_BLOCKING"), br[1], Text("PARAM_INCREASE")));
            var hr = ps.First(Code("hr"));
            if (hr != null)
                AppendFlatAndRatio(sb, hr, "PARAM_HR", "PARAM_HR", "PARAM_INCREASE");
            var hwir = ps.First(Code("hwir"));
            if (hwir != null && hwir.Length > 0 && hwir[0] != 0)
                AppendLine(
                    sb,
                    Fmt("%s %d%% %s", Text("UIIT_CTL_TC_ACQUISITION_WHAN"), hwir[0], Text("PARAM_INCREASE"))
                );
            var er = ps.First(Code("er"));
            if (er != null)
                AppendFlatAndRatio(sb, er, "PARAM_ER", "PARAM_ER", "PARAM_INCREASE");
            var onff = ps.First(Code("onff"));
            if (onff != null && onff.Length > 1 && onff[1] != 0)
                AppendLine(sb, Fmt(Text("PARAM_ONFF_CONSUME_MP"), onff[0] / 1000, onff[1]));
            var mc = ps.First(CodeMc);
            if (mc != null && mc.Length > 1 && mc[0] == 2 && mc[1] >= 2)
                AppendLine(sb, Fmt("%s %d%s", Text("PARAM_MC_COUNT"), mc[1], Text("UIIT_STT_COUNT")));
        }

        private bool TryFormatAreaLine(int[] area, out string line)
        {
            line = string.Empty;
            if (area == null || area.Length < 5)
                return false;
            switch (area[1])
            {
                case 1:
                case 2:
                {
                    var rangeKey = area[1] == 1 ? "UIIT_STT_NEAR_RANGE" : "UIIT_STT_FRONT_RANGE";
                    line =
                        area[3] != 0
                            ? Fmt(
                                "%s %s %.1fm (%s %d)",
                                Text(rangeKey),
                                Text("UIIT_STT_RADIUS"),
                                area[2] / 10.0,
                                Text("UIIT_STT_SAME_TIME_ATTACK"),
                                area[3]
                            )
                            : Fmt("%s %s %.1fm", Text(rangeKey), Text("UIIT_STT_RADIUS"), area[2] / 10.0);
                    return true;
                }
                case 3:
                case 4:
                    line =
                        area[4] != 0
                            ? Fmt(
                                "%s (%s %d), %s %s -%d%%",
                                Text("UIIT_STT_PIERCING_RANGE"),
                                Text("UIIT_STT_PIERCING_NUM"),
                                area[3],
                                Text("UIIT_STT_DAMAGE"),
                                Text("PARAM_DECREASE"),
                                area[4]
                            )
                            : Fmt(
                                "%s (%s %d)",
                                Text("UIIT_STT_PIERCING_RANGE"),
                                Text("UIIT_STT_PIERCING_NUM"),
                                area[3]
                            );
                    return true;
                case 5:
                    line = " ";
                    return true;
                case 6:
                    line =
                        area[3] != 0
                            ? Fmt(
                                "%s %s %.1fm (%s %d)",
                                Text("UIIT_STT_TRANSITION_RANGE"),
                                Text("UIIT_STT_DISTANCE"),
                                area[2] / 10.0,
                                Text("UIIT_STT_TRANSITION_COUNT"),
                                area[3]
                            )
                            : Fmt(
                                "%s %s %.1fm",
                                Text("UIIT_STT_TRANSITION_RANGE"),
                                Text("UIIT_STT_DISTANCE"),
                                area[2] / 10.0
                            );
                    return true;
                default:
                    return false;
            }
        }

        private void AppendAreaLines(StringBuilder sb, SkillParams ps, SkillRecord skill)
        {
            foreach (var area in ps.Areas())
            {
                if (area == null || area.Length < 5)
                    continue;
                if (
                    area[0] == 3
                    && (
                        skill.UI_SkillName == "SN_SKILL_EU_WIZARD_FIREA_TRAP_A"
                        || skill.UI_SkillName == "SN_SKILL_EU_WIZARD_FIREA_TRAP_B"
                    )
                )
                    continue;
                if (TryFormatAreaLine(area, out var line))
                    AppendLine(sb, line);
            }
        }

        private void AppendSupportEffectLines(StringBuilder sb, SkillParams ps)
        {
            var hpi = ps.First(Code("hpi"));
            if (hpi != null)
            {
                if (hpi.Length > 0 && hpi[0] != 0)
                    AppendLine(
                        sb,
                        Fmt("%s%s %d %s", Text("PARAM_MAX"), Text("PARAM_HP"), hpi[0], Text("PARAM_INCREASE"))
                    );
                if (hpi.Length > 1 && hpi[1] != 0)
                    AppendLine(
                        sb,
                        Fmt("%s%s %d%% %s", Text("PARAM_MAX"), Text("PARAM_HP"), hpi[1], Text("PARAM_INCREASE"))
                    );
            }
            var mpi = ps.First(Code("mpi"));
            if (mpi != null)
            {
                if (mpi.Length > 0 && mpi[0] != 0)
                    AppendLine(
                        sb,
                        Fmt("%s%s %d %s", Text("PARAM_MAX"), Text("PARAM_MP"), mpi[0], Text("PARAM_INCREASE"))
                    );
                if (mpi.Length > 1 && mpi[1] != 0)
                    AppendLine(
                        sb,
                        Fmt("%s%s %d%% %s", Text("PARAM_MAX"), Text("PARAM_MP"), mpi[1], Text("PARAM_INCREASE"))
                    );
            }
            var rhru = ps.First(Code("rhru"));
            if (rhru != null)
            {
                if (rhru.Length > 0 && rhru[0] != 0)
                    AppendLine(
                        sb,
                        Fmt(
                            "%s %s %s %d%% %s",
                            Text("PARAM_HP"),
                            Text("UIIT_STT_EU_HEAL"),
                            Text("UIIT_STT_EU_RECEIVE_AMOUNT"),
                            rhru[0],
                            Text("PARAM_INCREASE")
                        )
                    );
                if (rhru.Length > 1 && rhru[1] != 0)
                    AppendLine(
                        sb,
                        Fmt(
                            "%s %s %d%% %s",
                            Text("PARAM_PSKILL_CONSUME_MP"),
                            Text("UIIT_STT_EU_RECEIVE_AMOUNT"),
                            rhru[1],
                            Text("PARAM_INCREASE")
                        )
                    );
            }
            var dcmp = ps.First(Code("dcmp"));
            if (dcmp != null && dcmp.Length > 0 && dcmp[0] != 0)
                AppendLine(sb, Fmt("%s %d%% %s", Text("PARAM_PSKILL_CONSUME_MP"), dcmp[0], Text("PARAM_DECREASE")));
            var pw = ps.First(Code("pw"));
            if (pw != null)
            {
                if (pw.Length > 1 && pw[1] != 0)
                    AppendLine(sb, Fmt("%s %d", Text("PARAM_HP"), pw[1]));
                if (pw.Length > 2 && pw[2] != 0)
                {
                    if ((pw[0] & 4) != 0)
                        AppendLine(sb, Fmt("%s %d", Text("PARAM_PD"), pw[2]));
                    if ((pw[0] & 8) != 0)
                        AppendLine(sb, Fmt("%s %d", Text("PARAM_MD"), pw[2]));
                }
                if (pw.Length > 3 && pw[3] != 0)
                {
                    if ((pw[0] & 4) != 0)
                        AppendLine(sb, Fmt("%s %d", Text("PARAM_PR"), pw[3]));
                    if ((pw[0] & 8) != 0)
                        AppendLine(sb, Fmt("%s %d", Text("PARAM_MR"), pw[3]));
                }
            }
            foreach (var hasteKey in new[] { "hste", "hst2", "hst3" })
            {
                var haste = ps.First(Code(hasteKey));
                if (haste != null && haste.Length > 0 && haste[0] != 0)
                    AppendLine(sb, Fmt("%s %d%% %s", Text("PARAM_HSTE"), haste[0], Text("PARAM_INCREASE")));
            }
            var irgc = ps.First(Code("irgc"));
            if (irgc != null)
            {
                if (irgc.Length > 0 && irgc[0] != 0)
                    AppendLine(
                        sb,
                        Fmt("%s %s %d%% %s", Text("PARAM_HP"), Text("PARAM_IRGC"), irgc[0], Text("PARAM_INCREASE"))
                    );
                if (irgc.Length > 1 && irgc[1] != 0)
                    AppendLine(
                        sb,
                        Fmt("%s %s %d%% %s", Text("PARAM_MP"), Text("PARAM_IRGC"), irgc[1], Text("PARAM_INCREASE"))
                    );
            }
            var apru = ps.First(Code("apru"));
            if (apru != null)
            {
                if (apru.Length > 0 && apru[0] != 0)
                    AppendLine(sb, Fmt("%s %d%% %s", Text("PARAM_PA"), apru[0], Text("PARAM_INCREASE")));
                if (apru.Length > 1 && apru[1] != 0)
                    AppendLine(sb, Fmt("%s %d%% %s", Text("PARAM_MA"), apru[1], Text("PARAM_INCREASE")));
            }
            var apau = ps.First(Code("apau"));
            if (apau != null)
            {
                if (apau.Length > 0 && apau[0] != 0)
                    AppendLine(sb, Fmt("%s %d %s", Text("PARAM_PA"), apau[0], Text("PARAM_INCREASE")));
                if (apau.Length > 1 && apau[1] != 0)
                    AppendLine(sb, Fmt("%s %d %s", Text("PARAM_MA"), apau[1], Text("PARAM_INCREASE")));
            }
            var spda = ps.First(Code("spda"));
            if (spda != null)
            {
                if (spda.Length > 0 && spda[0] != 0)
                    AppendLine(sb, Fmt("%s %d%% %s", Text("PARAM_SPD"), spda[0], Text("PARAM_DECREASE")));
                if (spda.Length > 1 && spda[1] != 0)
                    AppendLine(sb, Fmt("%s %d %s", Text("PARAM_PA"), spda[1], Text("PARAM_INCREASE")));
            }
            var terd = ps.First(Code("terd"));
            if (terd != null && terd.Length > 0 && terd[0] != 0)
                AppendLine(sb, Fmt("%s %d %s", Text("PARAM_ER"), terd[0], Text("PARAM_DECREASE")));
            var thrd = ps.First(Code("thrd"));
            if (thrd != null && thrd.Length > 0 && thrd[0] != 0)
                AppendLine(sb, Fmt("%s %d %s", Text("PARAM_HR"), thrd[0], Text("PARAM_DECREASE")));
            var tele = ps.First(Code("tele"));
            if (tele != null && tele.Length > 0 && tele[0] != 0)
                AppendLine(sb, Fmt("%s %.1fm", Text("PARAM_TELE"), tele[1] / 10.0));
            var tel2 = ps.First(Code("tel2"));
            if (tel2 != null && tel2.Length > 1 && tel2[1] != 0)
                AppendLine(sb, Fmt("%s %.1fm", Text("PARAM_TELE"), tel2[1] / 10.0));
            var pola = ps.First(Code("pola"));
            if (pola != null && pola.Length > 1 && pola[1] != 0)
                AppendLine(sb, Fmt("%s(%s %d)", Text("PARAM_POLA"), Text("UIIT_STT_LEVEL_LV"), pola[1]));
            var summ = ps.First(Code("summ"));
            if (summ != null)
            {
                if (!ps.Has(CodeDura) && summ.Length > 0)
                    AppendLine(sb, Fmt("%s %d%s", Text("PARAM_DURA"), summ[0] / 1000, Text("PARAM_SECOND")));
                if (summ.Length > 3 && summ[3] != 0)
                    AppendLine(sb, Fmt("%s %d", Text("PARAM_PA"), summ[3]));
                if (summ.Length > 4 && summ[4] != 0)
                    AppendLine(sb, Fmt("%s %d", Text("PARAM_MA"), summ[4]));
            }
        }

        private static readonly string[] ImbueCodes = { "fz", "fb", "es", "bu", "ps" };
        private static readonly string[] StateCodes =
        {
            "se",
            "rt",
            "sl",
            "fe",
            "my",
            "bl",
            "dn",
            "st",
            "ds",
            "ca",
            "cssr",
            "csit",
            "cspd",
            "csmd",
            "cshp",
            "csmp",
        };

        private void AppendStateEffectLines(StringBuilder sb, SkillParams ps)
        {
            for (var slot = 0; slot < ImbueCodes.Length; slot++)
            {
                var values = ps.First(Code(ImbueCodes[slot]));
                if (values == null || values.Length < 2)
                    continue;
                if (slot == 3)
                    AppendLine(
                        sb,
                        Fmt(
                            "%s%s %d%% (%s%d, %s %d)",
                            Text("PARAM_BU"),
                            Text("UIIT_STT_PROBABILITY"),
                            values[1],
                            Text("PARAM_POWER"),
                            values[0],
                            Text("UIIT_STT_LEVEL_LV"),
                            values.Length > 2 ? values[2] : 0
                        )
                    );
                else
                    AppendLine(
                        sb,
                        Fmt(
                            "%s%s %d%% (%s%d)",
                            Text("PARAM_" + ImbueCodes[slot].ToUpperInvariant()),
                            Text("UIIT_STT_PROBABILITY"),
                            values[1],
                            Text("PARAM_POWER"),
                            values[0]
                        )
                    );
            }
            for (var i = 0; i < StateCodes.Length; i++)
            {
                var values = ps.First(Code(StateCodes[i]));
                if (values == null || values.Length < 3)
                    continue;
                var mc = ps.First(CodeMc);
                if (StateCodes[i] == "bl" && mc != null && mc.Length > 1 && mc[0] == 2 && mc[1] >= 2)
                    AppendLine(
                        sb,
                        Fmt(
                            "%s %d%s (%s%d%% %d%s, %.1f%s)",
                            Text(StateKeyForCode(StateCodes[i])),
                            values[2],
                            Text("UIIT_STT_GRADE"),
                            Text("UIIT_STT_PROBABILITY"),
                            values[1],
                            mc[1],
                            Text("UIIT_STT_COUNT"),
                            values[0] / 1000.0,
                            Text("PARAM_SECOND")
                        )
                    );
                else
                    AppendLine(
                        sb,
                        Fmt(
                            "%s %d%s (%s%d%%, %.1f%s)",
                            Text(StateKeyForCode(StateCodes[i])),
                            values[2],
                            Text("UIIT_STT_GRADE"),
                            Text("UIIT_STT_PROBABILITY"),
                            values[1],
                            values[0] / 1000.0,
                            Text("PARAM_SECOND")
                        )
                    );
            }
            var tb = ps.First(Code("tb"));
            if (tb != null && tb.Length >= 3)
                AppendLine(
                    sb,
                    Fmt(
                        "%s %d%s (%s%d%%)",
                        Text("PARAM_TIME_BOMB"),
                        tb[2],
                        Text("UIIT_STT_GRADE"),
                        Text("UIIT_STT_PROBABILITY"),
                        tb[1]
                    )
                );
        }

        private static string StateKeyForCode(string code) =>
            code switch
            {
                "se" => "PARAM_SLEEP",
                "rt" => "PARAM_ROOT",
                "sl" => "PARAM_SLOW",
                "fe" => "PARAM_FEAR",
                "my" => "PARAM_MYOPIA",
                "bl" => "PARAM_BLOOD",
                "dn" => "PARAM_DN",
                "st" => "PARAM_STUN",
                "ds" => "PARAM_DISEASE",
                "ca" => "PARAM_CHAOS",
                "cssr" => "PARAM_CURSE_STR",
                "csit" => "PARAM_CURSE_INT",
                "cspd" => "PARAM_CURSE_PD",
                "csmd" => "PARAM_CURSE_MD",
                "cshp" => "PARAM_CURSE_HP",
                "csmp" => "PARAM_CURSIE_MP",
                _ => "PARAM_" + code.ToUpperInvariant(),
            };

        private void AppendLinkEffectLines(StringBuilder sb, SkillParams ps, bool extended)
        {
            var lkdr = ps.First(Code("lkdr"));
            if (lkdr != null)
                AppendPhysicalMagical(sb, "%s %d%% %s", lkdr, "PARAM_ABSORB");
            var lkag = ps.First(Code("lkag"));
            if (lkag != null && lkag.Length > 0)
                AppendLine(sb, Fmt("%s %d%% %s", Text("PARAM_AGGRO"), lkag[0], Text("PARAM_ABSORB")));
            var lkdd = ps.First(Code("lkdd"));
            if (lkdd != null && lkdd.Length > 0)
                AppendLine(
                    sb,
                    Fmt("%s %s %d%%", Text("UIIT_STT_DAMAGE"), Text("UIIT_STT_EU_DISPERSION_RATIO"), lkdd[0])
                );
            var reflects = new[]
            {
                ("pwtt", "PARAM_WEAPON_PA_RATIO"),
                ("mwtt", "PARAM_WEAPON_MA_RATIO"),
                ("pwdt", "PARAM_WEAPON_PA_RATIO"),
                ("mwdt", "PARAM_WEAPON_MA_RATIO"),
                ("mwhh", "PARAM_WEAPON_MA_RATIO"),
                ("mwmh", "PARAM_WEAPON_MA_RATIO"),
                ("mwhs", "PARAM_WEAPON_MA_RATIO"),
            };
            foreach (var (code, key) in reflects)
            {
                var values = ps.First(Code(code));
                if (values != null && values.Length > 0)
                    AppendLine(sb, Fmt("%s %d%% %s", Text(key), values[0], Text("PARAM_REFLECT")));
            }
            var lkdh = ps.First(Code("lkdh"));
            if (lkdh != null)
            {
                if (lkdh.Length > 2 && lkdh[0] != 0)
                    AppendLine(
                        sb,
                        Fmt(
                            "%s %d%% %s%s (%s%d)",
                            Text("UIIT_STT_DAMAGE"),
                            lkdh[0],
                            Text("PARAM_HP"),
                            Text("PARAM_ABSORB"),
                            Text("PARAM_MAX"),
                            lkdh[2]
                        )
                    );
                if (lkdh.Length > 2 && lkdh[1] != 0)
                    AppendLine(
                        sb,
                        Fmt(
                            "%s %d%% %s%s (%s%d)",
                            Text("UIIT_STT_DAMAGE"),
                            lkdh[1],
                            Text("PARAM_MP"),
                            Text("PARAM_ABSORB"),
                            Text("PARAM_MAX"),
                            lkdh[2]
                        )
                    );
            }
            var mcap = ps.First(Code("mcap"));
            if (mcap != null && mcap.Length > 0)
                AppendLine(
                    sb,
                    Fmt(
                        "%s %s (%s %s %s %s %d)",
                        Text("SN_ITEM_ETC_TRANS_MONSTER"),
                        Text("UIIT_STT_EU_MAKE"),
                        Text("UIIT_STT_EU_POSSIBLE"),
                        Text("UIIT_STT_MONSTER"),
                        Text("PARAM_LV"),
                        mcap[0]
                    )
                );
            var msch = ps.First(Code("msch"));
            if (!extended && msch != null && msch.Length > 1 && msch[1] != 0)
                AppendLine(
                    sb,
                    Fmt(
                        "%s %s %s %s %d",
                        Text("PARAM_MAX"),
                        Text("UIIT_STT_EU_TRANS"),
                        Text("UIIT_STT_EU_POSSIBLE"),
                        Text("PARAM_LV"),
                        msch[1]
                    )
                );
            var pmhp = ps.First(Code("pmhp"));
            if (pmhp != null)
            {
                if (pmhp.Length > 1 && pmhp[1] != 0)
                    AppendLine(
                        sb,
                        Fmt("%s%s %d %s", Text("PARAM_MAX"), Text("PARAM_HP"), pmhp[1], Text("PARAM_DECREASE"))
                    );
                if (pmhp.Length > 2 && pmhp[2] != 0)
                    AppendLine(
                        sb,
                        Fmt("%s%s %d%% %s", Text("PARAM_MAX"), Text("PARAM_HP"), pmhp[2], Text("PARAM_DECREASE"))
                    );
            }
            var pmmp = ps.First(Code("pmmp"));
            if (pmmp != null)
            {
                if (pmmp.Length > 1 && pmmp[1] != 0)
                    AppendLine(
                        sb,
                        Fmt("%s%s %d %s", Text("PARAM_MAX"), Text("PARAM_MP"), pmmp[1], Text("PARAM_DECREASE"))
                    );
                if (pmmp.Length > 2 && pmmp[2] != 0)
                    AppendLine(
                        sb,
                        Fmt("%s%s %d%% %s", Text("PARAM_MAX"), Text("PARAM_MP"), pmmp[2], Text("PARAM_DECREASE"))
                    );
            }
            var pmdp = ps.First(Code("pmdp"));
            if (pmdp != null)
            {
                if (pmdp.Length > 1 && pmdp[1] != 0)
                    AppendLine(
                        sb,
                        Fmt("%s%s %d%% %s", Text("PARAM_MAX"), Text("PARAM_PD"), pmdp[1], Text("PARAM_DECREASE"))
                    );
                if (pmdp.Length > 2 && pmdp[2] != 0)
                    AppendLine(
                        sb,
                        Fmt("%s%s %d%% %s", Text("PARAM_MAX"), Text("PARAM_MD"), pmdp[2], Text("PARAM_DECREASE"))
                    );
            }
            var pmdg = ps.First(Code("pmdg"));
            if (pmdg != null)
            {
                if (pmdg.Length > 1 && pmdg[1] != 0)
                    AppendLine(sb, Fmt("%s %d%% %s", Text("UIIT_STT_PHY_DAMAGE"), pmdg[1], Text("PARAM_DECREASE")));
                if (pmdg.Length > 2 && pmdg[2] != 0)
                    AppendLine(sb, Fmt("%s %d%% %s", Text("UIIT_STT_MAG_DAMAGE"), pmdg[2], Text("PARAM_DECREASE")));
            }
        }

        private void AppendEndBuffLine(StringBuilder sb, string statKey, int ratio)
        {
            sb.Append(Fmt("%s %s ", Text("UIIT_STT_EU_END_BUFF"), Text(statKey)));
            AppendLine(sb, Fmt(Text("PARAM_TO_DECREASE_RATIO"), ratio));
        }

        private void AppendRecoveryEffectLines(StringBuilder sb, SkillParams ps)
        {
            var dgmp = ps.First(Code("dgmp"));
            if (dgmp != null && dgmp.Length > 0 && dgmp[0] != 0)
                AppendLine(
                    sb,
                    Fmt("%s %d%% %s %s", Text("UIIT_STT_DAMAGE"), dgmp[0], Text("PARAM_MP"), Text("PARAM_ABSORB"))
                );
            var chcr = ps.First(Code("chcr"));
            if (chcr != null && chcr.Length > 0 && chcr[0] != 0)
                AppendEndBuffLine(sb, "PARAM_HP", chcr[0]);
            var cmcr = ps.First(Code("cmcr"));
            if (cmcr != null && cmcr.Length > 0 && cmcr[0] != 0)
                AppendEndBuffLine(sb, "PARAM_MP", cmcr[0]);
            var heal = ps.First(Code("heal"));
            if (heal != null)
            {
                if (heal.Length > 0 && heal[0] != 0)
                    AppendLine(sb, Fmt("%s %d %s", Text("PARAM_HP"), heal[0], Text("PARAM_RECOVERY")));
                if (heal.Length > 1 && heal[1] != 0)
                    AppendLine(sb, Fmt("%s %d%% %s", Text("PARAM_HP"), heal[1], Text("PARAM_RECOVERY")));
                if (heal.Length > 2 && heal[2] != 0)
                    AppendLine(sb, Fmt("%s %d %s", Text("PARAM_MP"), heal[2], Text("PARAM_RECOVERY")));
                if (heal.Length > 3 && heal[3] != 0)
                    AppendLine(sb, Fmt("%s %d%% %s", Text("PARAM_MP"), heal[3], Text("PARAM_RECOVERY")));
            }
            var resu = ps.First(Code("resu"));
            if (resu != null)
            {
                if (resu.Length > 1 && resu[1] != 0)
                    AppendLine(
                        sb,
                        Fmt(
                            "%s(%s %d, %s %d%% %s)",
                            Text("PARAM_RESU"),
                            Text("UIIT_STT_LEVEL_LV"),
                            resu[0],
                            Text("PARAM_LOSE_EXP"),
                            resu[1],
                            Text("PARAM_RESTORE")
                        )
                    );
                else if (resu.Length > 0 && resu[0] != 0)
                    AppendLine(sb, Fmt("%s(%s %d)", Text("PARAM_RESU"), Text("UIIT_STT_LEVEL_LV"), resu[0]));
                else
                    AppendLine(sb, Text("PARAM_RESU"));
            }
            var cura = ps.First(Code("cura"));
            if (cura != null && cura.Length > 0 && cura[0] != 0)
                AppendLine(sb, Fmt("%s %d", Text("UIIT_STT_CURE_ALL"), cura[0]));
            var alcu = ps.First(Code("alcu"));
            if (alcu != null && alcu.Length > 0)
                AppendLine(sb, Fmt("%s %d%% %s", Text("PARAM_ALCU"), alcu[0], Text("PARAM_INCREASE")));
            var luck = ps.First(Code("luck"));
            if (luck != null && luck.Length > 0)
                AppendLine(sb, Fmt("%s %d%% %s", Text("PARAM_LUCK"), luck[0], Text("PARAM_INCREASE")));
            var saps = ps.First(Code("saps"));
            if (saps != null && saps.Length > 1)
            {
                if ((saps[0] & 4) != 0)
                    AppendLine(sb, Fmt("%s %d%%", Text("PARAM_PSKILL_SYMPATHY"), saps[1]));
                if ((saps[0] & 8) != 0)
                    AppendLine(sb, Fmt("%s %d%%", Text("PARAM_MSKILL_SYMPATHY"), saps[1]));
            }
        }

        private static string SetCodeText(int value)
        {
            if (value == 0)
                return string.Empty;
            var chars = new List<char>(4);
            for (var shift = 24; shift >= 0; shift -= 8)
            {
                var ch = (value >> shift) & 0xFF;
                if (ch == 0)
                    continue;
                chars.Add((char)ch);
            }
            return new string(chars.ToArray());
        }

        private void AppendSetEffectLine(StringBuilder sb, int[] setv)
        {
            if (setv == null || setv.Length < 2)
                return;
            var code = SetCodeText(setv[0]);
            var value = setv[1];
            string line = null;
            if (code == "E1SA" || code == "E2SA" || code == "E2AA")
                line = Fmt("%s %d%% %s", Text("PARAM_PA"), value, Text("PARAM_INCREASE"));
            else if (code == "E2AH")
                line = Fmt("%s %d %s ", Text("PARAM_HR"), value, Text("PARAM_INCREASE"));
            else if (code == "WIMD")
                line = Fmt("%s %d%% %s ", Text("PARAM_PSKILL_CONSUME_MP"), value, Text("PARAM_DECREASE"));
            else if (code == "WIRU" || code == "CBRA")
                line = Fmt("%s %.1fm %s ", Text("PARAM_RU"), value / 10.0, Text("PARAM_INCREASE"));
            else if (code == "DSER" || code == "MUER")
                line = Fmt("%s %.1fm %s ", Text("PARAM_EFF_RANGE"), value / 10.0, Text("PARAM_INCREASE"));
            else if (code == "EAAT" || code == "COAT" || code == "FIAT" || code == "LIAT")
                line = Fmt("%s %d%% %s ", Text("PARAM_MA"), value, Text("PARAM_INCREASE"));
            else if (code == "RPDU")
                line = Fmt("%s %d %s ", Text("PARAM_POISON_DAMAGE"), value, Text("PARAM_INCREASE"));
            else if (code == "RPTU")
                line = Fmt("%s %s %d %s ", Text("PARAM_PS"), Text("PARAM_POWER"), value, Text("PARAM_INCREASE"));
            else if (code == "RPBU" || code == "STDU")
                line = Fmt(
                    "%s %.1f%s %s ",
                    Text("PARAM_DURA"),
                    value / 1000.0,
                    Text("PARAM_SECOND"),
                    Text("PARAM_INCREASE")
                );
            else if (code == "STSP")
                line = Fmt("%s %d%% %s", Text("PARAM_HSTE"), value, Text("PARAM_INCREASE"));
            else if (code == "CBAT" || code == "DGAT")
                line = Fmt("%s %d%% %s", Text("PARAM_PA"), value, Text("PARAM_INCREASE"));
            else if (code == "DTDR")
                line = Fmt("%s %d%% %s", Text("PARAM_DURA"), value, Text("PARAM_INCREASE"));
            else if (code == "DTAT" || code == "BLAT" || code == "TRAT" || code == "MUAT" || code == "HLAT")
                line = Fmt("%s %d%% %s", Text("PARAM_MA"), value, Text("PARAM_INCREASE"));
            else if (code == "DGAA")
                line = Fmt("%s %d %s", Text("PARAM_PA"), value, Text("PARAM_INCREASE"));
            else if (code == "DGHR")
                line = Fmt("%s %d %s", Text("PARAM_HR"), value, Text("PARAM_INCREASE"));
            else if (code == "BSHP")
                line = Fmt("%s %d %s", Text("PARAM_LIFE_STEAL"), value, Text("PARAM_INCREASE"));
            else if (code == "SAAA")
                line = Fmt("%s %d %s", Text("UIIT_STT_EU_CRUALSPELL_ATTACK"), value, Text("PARAM_INCREASE"));
            else if (code == "TRAA")
                line = Fmt("%s %d %s", Text("UIIT_STT_EU_TRAP_DEMAGE"), value, Text("PARAM_INCREASE"));
            else if (code == "MUCR" || code == "DSCR")
                line = Fmt("%s %d %s", Text("PARAM_RESIST"), value, Text("PARAM_INCREASE"));
            else if (code == "DSMD")
                line = Fmt(
                    "%s %d %s (%s %d %s)",
                    Text("PARAM_PSKILL_CONSUME_MP"),
                    setv.Length > 2 ? setv[2] : 0,
                    Text("PARAM_DECREASE"),
                    Text("PARAM_MAX"),
                    value,
                    Text("PARAM_DECREASE")
                );
            else if (code == "HLRU")
                line = Fmt("%s %d%% %s", Text("PARAM_HEAL_HP"), value, Text("PARAM_INCREASE"));
            else if (code == "BDMD" || code == "HLMD")
                line = Fmt("%s %d%% %s", Text("PARAM_PSKILL_CONSUME_MP"), value, Text("PARAM_DECREASE"));
            else if (code == "HLFS" || code == "HLMI" || code == "HLBP" || code == "HLSM")
            {
                var statKey =
                    code == "HLFS" ? "PARAM_STR"
                    : code == "HLMI" ? "PARAM_INT"
                    : code == "HLBP" ? "PARAM_PD"
                    : "PARAM_MD";
                line = Fmt(
                    "%s %s %d %s",
                    Text("UIIT_STT_EU_WHEN_A_BLESSING"),
                    Text(statKey),
                    value,
                    Text("PARAM_INCREASE")
                );
            }
            if (line != null)
                AppendLine(sb, line);
        }

        private void AppendItemEffectLines(StringBuilder sb, SkillParams ps)
        {
            foreach (var setv in ps.All(CodeSetv))
                AppendSetEffectLine(sb, setv);
            var pdmg = ps.First(Code("pdmg"));
            if (pdmg != null && pdmg.Length > 0)
                AppendLine(sb, Fmt("%s %s %d", Text("UIIT_STT_EU_ABSOLUTE"), Text("UIIT_STT_DAMAGE"), pdmg[0]));
            var dmgt = ps.First(Code("dmgt"));
            if (dmgt != null)
            {
                for (var i = 0; i < 2 && i < dmgt.Length; i++)
                    if (dmgt[i] != 0)
                        AppendLine(sb, Fmt("%s %d%%", Text("UIIT_STT_EU_ABSORB_RATIO"), dmgt[i]));
            }
            var tnt2 = ps.First(CodeTnt2);
            if (tnt2 != null)
            {
                if (tnt2.Length > 0 && tnt2[0] != 0)
                    AppendLine(sb, Fmt("%s %d", Text("UIIT_STT_EU_TAUNT"), tnt2[0]));
                if (tnt2.Length > 1 && tnt2[1] != 0)
                    AppendLine(sb, Fmt("%s %d%% %s", Text("PARAM_AGGRO"), tnt2[1], Text("PARAM_INCREASE")));
            }
            var dtnt = ps.First(Code("dtnt"));
            if (dtnt != null)
                AppendFlatAndRatio(sb, dtnt, "PARAM_AGGRO", "PARAM_AGGRO", "PARAM_DECREASE");
            var statBonuses = new[] { ("stri", "PARAM_STR"), ("inti", "PARAM_INT") };
            foreach (var (code, key) in statBonuses)
            {
                var values = ps.First(Code(code));
                if (values == null)
                    continue;
                if (values.Length > 0 && values[0] != 0)
                    AppendLine(sb, Fmt("%s %d %s", Text(key), values[0], Text("PARAM_INCREASE")));
                if (values.Length > 1 && values[1] != 0)
                    AppendLine(sb, Fmt(Text("UIIT_STT_EU_PSKILL_LIMIT_APPLY"), values[1]));
            }
            var lfst = ps.First(Code("lfst"));
            if (lfst != null && lfst.Length > 0)
                AppendLine(sb, Fmt("%s %s %d", Text("PARAM_HP"), Text("PARAM_ABSORB"), lfst[0]));
            var tran = ps.First(Code("tran"));
            if (tran != null)
            {
                if (tran.Length > 0 && tran[0] != 0)
                    AppendLine(sb, Fmt("%s %s %d", Text("PARAM_HP"), Text("PARAM_TRANS"), tran[0]));
                if (tran.Length > 1 && tran[1] != 0)
                    AppendLine(sb, Fmt("%s %s %d", Text("PARAM_MP"), Text("PARAM_TRANS"), tran[1]));
            }
            var spi = ps.First(Code("spi"));
            if (spi != null && spi.Length > 0)
                AppendLine(sb, Fmt(Text("PARAM_SKILL_POINT_AMOUNT"), spi[0]));
            var hwit = ps.First(Code("hwit"));
            if (hwit != null && hwit.Length > 0)
                AppendLine(sb, Fmt(Text("PARAM_HWAN_TIME_INCREASE"), hwit[0]));
            var bldr = ps.First(Code("bldr"));
            if (bldr != null)
            {
                if (bldr.Length > 1 && bldr[1] != 0)
                    AppendLine(sb, Fmt("%s %s %d%%", Text("UIIT_STT_PHY_DAMAGE"), Text("PARAM_RETURN"), bldr[1]));
                if (bldr.Length > 2 && bldr[2] != 0)
                    AppendLine(sb, Fmt("%s %s %d%%", Text("UIIT_STT_MAG_DAMAGE"), Text("PARAM_RETURN"), bldr[2]));
            }
            var msr = ps.First(Code("msr"));
            if (msr != null && msr.Length > 0)
                AppendLine(sb, Fmt(Text("PARAM_MP_ABSORB_RATE"), msr[0]));
            var gdr = ps.First(Code("gdr"));
            if (gdr != null && gdr.Length > 0)
                AppendLine(sb, Fmt(Text("PARAM_GOLD_DROP_RATE"), gdr[0]));
        }

        private enum CureLineStyle
        {
            Power,
            Grade,
            Probability,
        }

        private void AppendCureLine(
            StringBuilder sb,
            CureLineStyle style,
            string stateKey,
            string actionKey,
            int[] values
        )
        {
            string line;
            switch (style)
            {
                case CureLineStyle.Power:
                    line = Fmt("%s%s (%s %d)", Text(stateKey), Text(actionKey), Text("PARAM_POWER"), values[1]);
                    break;
                case CureLineStyle.Grade:
                    line = Fmt("%s%s (%d %s)", Text(stateKey), Text(actionKey), values[2], Text("UIIT_STT_GRADE"));
                    break;
                default:
                    line = Fmt(
                        "%s%s %d%% %s (%d %s)",
                        Text(stateKey),
                        Text("UIIT_STT_PROBABILITY"),
                        values[1],
                        Text(actionKey),
                        values[2],
                        Text("UIIT_STT_GRADE")
                    );
                    break;
            }
            AppendLine(sb, line);
        }

        private void AppendCureGroup(
            StringBuilder sb,
            CureLineStyle style,
            int[] values,
            uint groupMask,
            string groupKey,
            (uint Mask, string Key)[] members,
            string actionKey
        )
        {
            if ((values[0] & groupMask) == groupMask)
            {
                AppendCureLine(sb, style, groupKey, actionKey, values);
                return;
            }
            foreach (var member in members)
                if ((values[0] & member.Mask) != 0)
                    AppendCureLine(sb, style, member.Key, actionKey, values);
        }

        private void AppendImbueCureLines(StringBuilder sb, int[] values, string actionKey)
        {
            AppendCureGroup(
                sb,
                CureLineStyle.Power,
                values,
                0x1C,
                "PARAM_WEAKLY",
                new[] { (0x04u, "PARAM_ES"), (0x08u, "PARAM_BU"), (0x10u, "PARAM_PS") },
                actionKey
            );
            AppendCureGroup(
                sb,
                CureLineStyle.Power,
                values,
                0x03,
                "PARAM_RESTRICTION",
                new[] { (0x01u, "PARAM_FZ"), (0x02u, "PARAM_FB") },
                actionKey
            );
            if ((values[0] & 0x20) != 0)
                AppendCureLine(sb, CureLineStyle.Power, "PARAM_CURSING", actionKey, values);
        }

        private void AppendStateCureLines(StringBuilder sb, CureLineStyle style, int[] values, string actionKey)
        {
            if ((values[0] & 0x1000) != 0)
                AppendCureLine(sb, style, "PARAM_STONE", actionKey, values);
            if ((values[0] & 0x4000) != 0)
                AppendCureLine(sb, style, "PARAM_STUN", actionKey, values);
            AppendCureGroup(
                sb,
                style,
                values,
                0x1E2800,
                "PARAM_WEAKLY",
                new[]
                {
                    (0x000800u, "PARAM_BLOOD"),
                    (0x002000u, "PARAM_DN"),
                    (0x020000u, "PARAM_CURSE_PD"),
                    (0x040000u, "PARAM_CURSE_MD"),
                    (0x080000u, "PARAM_CURSE_STR"),
                    (0x100000u, "PARAM_CURSE_INT"),
                },
                actionKey
            );
            AppendCureGroup(
                sb,
                style,
                values,
                0x1C0,
                "PARAM_RESTRICTION",
                new[] { (0x040u, "PARAM_SLEEP"), (0x080u, "PARAM_ROOT"), (0x100u, "PARAM_SLOW") },
                actionKey
            );
            if ((values[0] & 0x1E18600) != 0)
            {
                AppendCureLine(sb, style, "PARAM_CURSING", actionKey, values);
                return;
            }
            var curseBits = new[]
            {
                (0x0000020u, "PARAM_ZB"),
                (0x0000200u, "PARAM_FEAR"),
                (0x0000400u, "PARAM_MYOPIA"),
                (0x0008000u, "PARAM_DISEASE"),
                (0x0010000u, "PARAM_CHAOS"),
                (0x0200000u, "PARAM_CURSE_HP"),
                (0x0400000u, "PARAM_CURSIE_MP"),
                (0x0800000u, "PARAM_CUNTROL"),
                (0x1000000u, "PARAM_TIME_BOMB"),
            };
            for (var i = 0; i < curseBits.Length; i++)
            {
                if ((values[0] & curseBits[i].Item1) == 0)
                    continue;
                if (i == 0 && style == CureLineStyle.Grade)
                    AppendLine(
                        sb,
                        Fmt("%s%s (%s %d)", Text("PARAM_ZB"), Text(actionKey), Text("PARAM_POWER"), values[2])
                    );
                else
                    AppendCureLine(sb, style, curseBits[i].Item2, actionKey, values);
            }
        }

        private void AppendStealthLines(StringBuilder sb, int[] values, string detectKey)
        {
            var keys = new[] { "PARAM_STEALTH", "PARAM_INVISIBLE" };
            for (var i = 0; i < 2; i++)
            {
                if ((values[0] & (1u << i)) == 0)
                    continue;
                if (detectKey != null)
                    AppendLine(
                        sb,
                        Fmt("%s %s %d %s", Text(keys[i]), Text(detectKey), values[1], Text("UIIT_STT_GRADE"))
                    );
                else
                    AppendLine(sb, Fmt("%s %d %s", Text(keys[i]), values[1], Text("UIIT_STT_GRADE")));
            }
        }

        private void AppendCureEffectLines(StringBuilder sb, SkillParams ps)
        {
            var curt = ps.First(Code("curt"));
            if (curt != null)
                AppendImbueCureLines(sb, curt, "PARAM_CURE");
            var curl = ps.First(Code("curl"));
            if (curl != null)
                AppendStateCureLines(sb, CureLineStyle.Grade, curl, "PARAM_CURE");
            var reat = ps.First(Code("reat"));
            if (reat != null)
                AppendImbueCureLines(sb, reat, "PARAM_DECREASE");
            var bgra = ps.First(Code("bgra"));
            if (bgra != null)
                AppendImbueCureLines(sb, bgra, "PARAM_DECREASE");
            var real = ps.First(Code("real"));
            if (real != null)
                AppendStateCureLines(sb, CureLineStyle.Probability, real, "PARAM_DECREASE");
            var dmgr = ps.First(Code("dmgr"));
            if (dmgr != null)
            {
                if (dmgr.Length > 0 && dmgr[0] != 0)
                    AppendLine(
                        sb,
                        Fmt(
                            "%s %s %s %d%%",
                            Text("UIIT_STT_DAMAGE"),
                            Text("PARAM_RETURN"),
                            Text("UIIT_STT_PROBABILITY"),
                            dmgr[0]
                        )
                    );
                if (dmgr.Length > 1 && dmgr[1] != 0)
                    AppendLine(
                        sb,
                        Fmt(
                            "%s %s %s %d%%",
                            Text("UIIT_STT_PHY_DAMAGE"),
                            Text("PARAM_RETURN"),
                            Text("UIIT_STT_EU_RATIO"),
                            dmgr[1]
                        )
                    );
                if (dmgr.Length > 2 && dmgr[2] != 0)
                    AppendLine(
                        sb,
                        Fmt(
                            "%s %s %s %d%%",
                            Text("UIIT_STT_MAG_DAMAGE"),
                            Text("PARAM_RETURN"),
                            Text("UIIT_STT_EU_RATIO"),
                            dmgr[2]
                        )
                    );
                if (dmgr.Length > 3 && dmgr[3] != 0)
                    AppendLine(
                        sb,
                        Fmt(
                            "%s %s %s %.1fm",
                            Text("UIIT_STT_DAMAGE"),
                            Text("PARAM_RETURN"),
                            Text("UIIT_STT_RADIUS"),
                            dmgr[3] / 10.0
                        )
                    );
            }
            var abnb = ps.First(Code("abnb"));
            if (abnb != null && abnb.Length > 0 && abnb[0] != 0)
                AppendLine(
                    sb,
                    Fmt(
                        "%s %d%s",
                        Text("UIIT_STT_EU_ABNORMAL_VALID_RANGE"),
                        abnb[0] / 10,
                        Text("UIIT_STT_DISTANCE_UNIT")
                    )
                );
            var dtt = ps.First(Code("dtt"));
            if (dtt != null)
                AppendStealthLines(sb, dtt, "PARAM_DETECT");
            var dttp = ps.First(Code("dttp"));
            if (dttp != null)
                AppendStealthLines(sb, dttp, "PARAM_DETECT");
            var hide = ps.First(Code("hide"));
            if (hide != null)
                AppendStealthLines(sb, hide, null);
            var dcri = ps.First(Code("dcri"));
            if (dcri != null && dcri.Length > 0 && dcri[0] != 0)
                AppendLine(
                    sb,
                    Fmt("%s %s %d %s", Text("PARAM_CRITICAL"), Text("PARAM_ER"), dcri[0], Text("PARAM_INCREASE"))
                );
            var stns = ps.First(Code("stns"));
            if (stns != null)
            {
                if (stns.Length > 0 && stns[0] != 0)
                    AppendLine(sb, Fmt(Text("UIIT_TOOLTIP_CURSING_STONE_01"), stns[0] / 1000));
                if (stns.Length > 2 && stns[2] != 0 && stns[1] != 0)
                    AppendLine(sb, Fmt(Text("UIIT_TOOLTIP_CURSING_STONE_02"), stns[2] / 1000, stns[1]));
            }
            var expu = ps.First(Code("expu"));
            if (expu != null && expu.Length > 0 && expu[0] != 0)
                AppendLine(sb, Fmt("%s %d %%", Text("PARAM_EXPU"), expu[0]));
        }

        private sealed class AccumulatedEffects
        {
            private static readonly string[] SlotCodes =
            {
                "fz",
                "fb",
                "es",
                "bu",
                "ps",
                "se",
                "rt",
                "sl",
                "fe",
                "my",
                "bl",
                "dn",
                "st",
                "ds",
                "ca",
                "cssr",
                "csit",
                "cspd",
                "csmd",
                "cshp",
                "csmp",
                "tb",
                "kb",
                "ko",
            };

            private readonly int[][] _values = new int[24][];
            private readonly int[] _value = new int[24];
            private readonly int[] _count = new int[24];
            private int _knockdownLevel;

            public void Accumulate(SkillParams ps)
            {
                var mc = ps.First(CodeMc);
                var hits = mc != null && mc.Length > 1 && mc[1] > 0 ? mc[1] : (mc != null ? 0 : 1);
                for (var slot = 0; slot < SlotCodes.Length; slot++)
                {
                    var values = ps.First(Code(SlotCodes[slot]));
                    if (values == null || values.Length == 0)
                        continue;
                    _values[slot] = values;
                    _value[slot] =
                        slot == 22 ? values[0]
                        : values.Length > 1 ? values[1]
                        : 0;
                    if (slot == 23)
                        _knockdownLevel = values[0];
                    _count[slot] += hits;
                }
            }

            public void Append(SkillTooltipContext ctx, StringBuilder sb)
            {
                for (var slot = 0; slot < 5; slot++)
                {
                    if (_count[slot] == 0 || _values[slot] == null)
                        continue;
                    var key = "PARAM_" + ImbueCodes[slot].ToUpperInvariant();
                    if (slot == 3)
                        AppendLine(
                            sb,
                            Fmt(
                                "%s%s %d%% (%d%s %s%d, %s %d)",
                                ctx.Text(key),
                                ctx.Text("UIIT_STT_PROBABILITY"),
                                _value[slot],
                                _count[slot],
                                ctx.Text("UIIT_STT_COUNT"),
                                ctx.Text("PARAM_POWER"),
                                _values[slot][0],
                                ctx.Text("UIIT_STT_LEVEL_LV"),
                                _values[slot].Length > 2 ? _values[slot][2] : 0
                            )
                        );
                    else
                        AppendLine(
                            sb,
                            Fmt(
                                "%s%s %d%% (%d%s %s%d)",
                                ctx.Text(key),
                                ctx.Text("UIIT_STT_PROBABILITY"),
                                _value[slot],
                                _count[slot],
                                ctx.Text("UIIT_STT_COUNT"),
                                ctx.Text("PARAM_POWER"),
                                _values[slot][0]
                            )
                        );
                }
                for (var i = 0; i < StateCodes.Length; i++)
                {
                    var slot = 5 + i;
                    if (_count[slot] == 0 || _values[slot] == null)
                        continue;
                    var values = _values[slot];
                    AppendLine(
                        sb,
                        Fmt(
                            "%s %d%s (%s%d%% %d%s, %.1f%s)",
                            ctx.Text(StateKeyForCode(StateCodes[i])),
                            values.Length > 2 ? values[2] : 0,
                            ctx.Text("UIIT_STT_GRADE"),
                            ctx.Text("UIIT_STT_PROBABILITY"),
                            _value[slot],
                            _count[slot],
                            ctx.Text("UIIT_STT_COUNT"),
                            values[0] / 1000.0,
                            ctx.Text("PARAM_SECOND")
                        )
                    );
                }
                if (_count[21] != 0 && _values[21] != null && _values[21].Length > 2)
                    AppendLine(
                        sb,
                        Fmt(
                            "%s %d%s (%s%d%% %d%s)",
                            ctx.Text("PARAM_TIME_BOMB"),
                            _values[21][2],
                            ctx.Text("UIIT_STT_GRADE"),
                            ctx.Text("UIIT_STT_PROBABILITY"),
                            _value[21],
                            _count[21],
                            ctx.Text("UIIT_STT_COUNT")
                        )
                    );
                if (_count[22] != 0)
                    AppendLine(
                        sb,
                        Fmt("%s %d%% (%d%s)", ctx.Text("PARAM_KB"), _value[22], _count[22], ctx.Text("UIIT_STT_COUNT"))
                    );
                if (_count[23] != 0)
                    AppendLine(
                        sb,
                        Fmt(
                            "%s %d%%(%d%s, %s %d)",
                            ctx.Text("PARAM_KO"),
                            _value[23],
                            _count[23],
                            ctx.Text("UIIT_STT_COUNT"),
                            ctx.Text("UIIT_STT_LEVEL_LV"),
                            _knockdownLevel
                        )
                    );
            }
        }
    }

    private sealed class SkillParams
    {
        private readonly Dictionary<uint, List<int[]>> _map = new();

        public static SkillParams Parse(int[] raw)
        {
            var result = new SkillParams();
            if (raw == null || raw.Length == 0)
                return result;
            var i = 1;
            while (i < raw.Length)
            {
                var code = unchecked((uint)raw[i]);
                if (code == 0)
                {
                    i++;
                    continue;
                }
                if (code == CodeEfr)
                {
                    if (i + 1 < raw.Length)
                    {
                        var slot = raw[i + 1];
                        if (slot >= 1 && slot <= 3)
                        {
                            var values = new int[Math.Min(6, raw.Length - i - 1)];
                            for (var j = 0; j < values.Length; j++)
                                values[j] = raw[i + 1 + j];
                            result.Add(code, values, 3);
                        }
                    }
                    i += 7;
                    continue;
                }
                if (code == CodeReqi)
                {
                    if (i + 2 < raw.Length)
                        result.Add(code, new[] { raw[i + 1], raw[i + 2] }, 5);
                    i += 3;
                    continue;
                }
                if (code == CodeSetv)
                {
                    if (i + 3 < raw.Length)
                        result.Add(code, new[] { raw[i + 1], raw[i + 2], raw[i + 3] }, 5);
                    i += 4;
                    continue;
                }
                if (code == CodeGetv)
                {
                    i += 2;
                    continue;
                }
                if (SkillParamValueCounts.TryGetValue(code, out var valueCount))
                {
                    if (valueCount < 0)
                        break;
                    var values = new int[Math.Min(valueCount, Math.Max(0, raw.Length - i - 1))];
                    for (var j = 0; j < values.Length; j++)
                        values[j] = raw[i + 1 + j];
                    result.Add(code, values, 16);
                    i += valueCount + 1;
                    continue;
                }
                i++;
            }
            return result;
        }

        private void Add(uint code, int[] values, int maxCount)
        {
            if (!_map.TryGetValue(code, out var list))
            {
                list = new List<int[]>();
                _map[code] = list;
            }
            if (list.Count < maxCount)
                list.Add(values);
        }

        public bool Has(uint code) => _map.ContainsKey(code) && _map[code].Count > 0;

        public int[] First(uint code) => _map.TryGetValue(code, out var list) && list.Count > 0 ? list[0] : null;

        public List<int[]> All(uint code) => _map.TryGetValue(code, out var list) ? list : new List<int[]>();

        public IEnumerable<int[]> Areas() => All(CodeEfr);

        public int[] Area(int slot)
        {
            foreach (var area in All(CodeEfr))
                if (area != null && area.Length > 0 && area[0] == slot)
                    return area;
            return null;
        }
    }
}

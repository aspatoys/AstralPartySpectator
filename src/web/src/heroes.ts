export interface HeroInfo {
  id: number
  name: string
  title: string
  tagline?: string
}

export const HERO_DATABASE: Record<number, HeroInfo> = {
  101: { id: 101, name: '帕露南', title: '商业之主', tagline: '远程购物，富甲一方' },
  102: { id: 102, name: '芬妮', title: '古怪神探', tagline: '华点发现，事件专家' },
  103: { id: 103, name: '阿兰娜', title: '社恐修女', tagline: '铁处女防御，鼓起勇气' },
  104: { id: 104, name: '小町', title: '暗影忍者', tagline: '忍术连击，复刻手牌' },
  105: { id: 105, name: '派德曼', title: '社员叔叔', tagline: '毫无主见，爆发潜能' },
  106: { id: 106, name: '帕帕拉', title: '猩红辣妹', tagline: '热辣风暴，战意高昂' },
  107: { id: 107, name: '恋', title: '游戏大师', tagline: '操纵胜率，策略至上' },
  108: { id: 108, name: '米米', title: '看板娘', tagline: '元气满满，星光闪耀' },
  109: { id: 109, name: 'Z3000', title: '垃圾箱', tagline: '回收变废为宝' },
  110: { id: 110, name: '潘大猛', title: '肉弹战车', tagline: '坚如磐石，不动如山' },
  111: { id: 111, name: '墨影', title: '小猎手', tagline: '潜行追踪，迅疾如风' },
  112: { id: 112, name: '璐璐', title: '史莱姆', tagline: '软萌分裂，黏液掌控' },
  113: { id: 113, name: '姬梦枫', title: '旗袍娘', tagline: '优雅身姿，连环打击' },
  114: { id: 114, name: '蓝海晴', title: '命运少女', tagline: '占卜运势，扭转因果' },
  115: { id: 115, name: '美咲', title: '太刀使', tagline: '一闪瞬杀，刀光凌厉' },
  116: { id: 116, name: '娜蒂斯', title: '绿洲女王', tagline: '统御沙丘，荒原之主' },
  117: { id: 117, name: '茉莉', title: '家政机器人', tagline: '超精密计算，忠实管家' },
  118: { id: 118, name: '阿尔', title: '暗区少主', tagline: '冷酷杀手，黑夜潜行' },
  119: { id: 119, name: '星魅琉华', title: '午夜闪光', tagline: '霓虹夜行，魅影交错' },
  120: { id: 120, name: '南希露', title: '网络魅影', tagline: '防火墙突破，数据掌控' },
  121: { id: 121, name: '凛', title: '新人调查员', tagline: '求知探索，洞悉真相' },
  122: { id: 122, name: '梅加斯', title: '机械超人', tagline: '机械重装，火力全开' },
  123: { id: 123, name: '姬梦朝', title: '风水师', tagline: '八卦五行，趋吉避凶' },
  124: { id: 124, name: '照', title: '三神御主', tagline: '神灵庇护，威仪万千' },
  125: { id: 125, name: '摩西', title: '枪匠', tagline: '精研军械，弹无虚发' },
  126: { id: 126, name: '真梦梓', title: '沼之蛟龙', tagline: '水雾潜伏，深水潜流' },
  127: { id: 127, name: '邦妮', title: '毒苹果', tagline: '甜美假面，致命剧毒' },
  128: { id: 128, name: '玲玲', title: '怪力乱神', tagline: '天生怪力，撼动山河' },
  129: { id: 129, name: '赛克斯', title: '魔渊幼体', tagline: '深渊共鸣，异界狂乱' },
  301: { id: 301, name: '超绝最可爱天使酱', title: '超天酱', tagline: '升天！网络天使降临' },
  302: { id: 302, name: '主播女孩', title: '糖糖', tagline: '吃药药，互动时间' },
  303: { id: 303, name: '吉尔·斯汀雷', title: '调酒师', tagline: '调制饮料，改变人生' },
  304: { id: 304, name: '多萝西·海兹', title: '多萝西', tagline: '闪烁机械眼，迷醉之夜' },
  305: { id: 305, name: '远野汉娜', title: '汉娜', tagline: '温婉优雅，清风拂面' },
  306: { id: 306, name: '橘雪莉', title: '雪莉', tagline: '活力四射，阳光满载' }
}

export function getHeroInfo(heroId?: string | number): HeroInfo | undefined {
  if (heroId == null) return undefined
  const num = Number(heroId)
  return HERO_DATABASE[num]
}

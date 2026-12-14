export interface HeroInfo {
  id: number;
  name: string;
  title: string;
}

export const HERO_DATABASE: Record<number, HeroInfo> = {
  101: { id: 101, name: "帕露南", title: "商业之主" },
  102: { id: 102, name: "芬妮", title: "古怪神探" },
  103: { id: 103, name: "阿兰娜", title: "社恐修女" },
  104: { id: 104, name: "小町", title: "暗影忍者" },
  105: { id: 105, name: "派德曼", title: "社员叔叔" },
  106: { id: 106, name: "帕帕拉", title: "猩红辣妹" },
  107: { id: 107, name: "恋", title: "游戏大师" },
  108: { id: 108, name: "米米", title: "看板娘" },
  109: { id: 109, name: "Z3000", title: "垃圾箱" },
  110: { id: 110, name: "潘大猛", title: "肉弹战车" },
  111: { id: 111, name: "墨影", title: "小猎手" },
  112: { id: 112, name: "璐璐", title: "史莱姆" },
  113: { id: 113, name: "姬梦枫", title: "旗袍娘" },
  114: { id: 114, name: "蓝海晴", title: "命运少女" },
  115: { id: 115, name: "美咲", title: "太刀使" },
  116: { id: 116, name: "娜蒂斯", title: "绿洲女王" },
  117: { id: 117, name: "茉莉", title: "家政机器人" },
  118: { id: 118, name: "阿尔", title: "暗区少主" },
  119: { id: 119, name: "星魅琉华", title: "午夜闪光" },
  120: { id: 120, name: "南希露", title: "网络魅影" },
  121: { id: 121, name: "凛", title: "新人调查员" },
  122: { id: 122, name: "梅加斯", title: "机械超人" },
  123: { id: 123, name: "姬梦朝", title: "风水师" },
  124: { id: 124, name: "照", title: "三神御主" },
  125: { id: 125, name: "摩西", title: "枪匠" },
  126: { id: 126, name: "真梦梓", title: "沼之蛟龙" },
  127: { id: 127, name: "邦妮", title: "毒苹果" },
  128: { id: 128, name: "玲玲", title: "怪力乱神" },
  129: { id: 129, name: "赛克斯", title: "魔渊幼体" },
  301: { id: 301, name: "超绝最可爱天使酱", title: "超天酱" },
  302: { id: 302, name: "主播女孩", title: "糖糖" },
  303: { id: 303, name: "吉尔·斯汀雷", title: "调酒师" },
  304: { id: 304, name: "多萝西·海兹", title: "多萝西" },
  305: { id: 305, name: "远野汉娜", title: "汉娜" },
  306: { id: 306, name: "橘雪莉", title: "雪莉" },
};

export function getHeroArtUrl(heroId?: number | null): string | null {
  if (!heroId) return null;
  return `/assets/heroes/UT_Item_Hero_${heroId}.png`;
}

export function getCardArtUrl(cardId: number): string {
  return `/assets/cards/UT_HandCard_${cardId}.png`;
}

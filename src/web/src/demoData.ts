import type { Snapshot } from './api'

export const DEMO_SNAPSHOT: Snapshot = {
  mode: 'OfficialPve',
  officialSpectating: true,
  status: 'InBattle',
  roomId: 'ROOM-882941',
  players: [
    {
      playerId: '7001824',
      slot: 1,
      nick: '星野喵喵酱',
      heroId: 101,
      heroName: '帕露南',
      hp: 9,
      maxHp: 10,
      gold: 58,
      attack: 2,
      defense: 2,
      handKnown: true,
      handCount: 5,
      cards: [
        {
          cardUid: 101,
          cardId: 10001,
          battleCost: 1,
          name: '能量爆发',
          description: '本回合出牌限制解除，并提升攻击力 +1。',
          purifyNum: 0
        },
        {
          cardUid: 102,
          cardId: 10001,
          battleCost: 1,
          name: '能量爆发',
          description: '本回合出牌限制解除，并提升攻击力 +1。',
          purifyNum: 0
        },
        {
          cardUid: 103,
          cardId: 20001,
          battleCost: 2,
          name: '超载护盾',
          description: '获得相当于当前防御力 2 倍的临时护盾，持续 1 回合。',
          purifyNum: 1
        },
        {
          cardUid: 104,
          cardId: 10003,
          battleCost: 0,
          name: '星光闪耀',
          description: '立即获得 12 枚星币，并抽一张牌。',
          purifyNum: 0
        },
        {
          cardUid: 105,
          cardId: 21001,
          battleCost: 3,
          name: '次元斩击',
          description: '对目标造成致命物理打击，无视 50% 防御。',
          isTemp: true
        }
      ]
    },
    {
      playerId: '6019482',
      slot: 2,
      nick: '暗夜执行官',
      heroId: 104,
      heroName: '小町',
      hp: 4,
      maxHp: 9,
      gold: 24,
      attack: 3,
      defense: 1,
      handKnown: true,
      handCount: 4,
      cards: [
        {
          cardUid: 201,
          cardId: 20003,
          battleCost: 2,
          name: '忍术·替身',
          description: '受到致命伤害时保留 1 点生命并瞬移至安全区域。',
          purifyNum: 2
        },
        {
          cardUid: 202,
          cardId: 20006,
          battleCost: 1,
          name: '幻影手里剑',
          description: '连续投掷手里剑，造成随机 2~4 点范围伤害。'
        },
        {
          cardUid: 203,
          cardId: 10004,
          battleCost: 1,
          name: '敏捷步伐',
          description: '移动距离固定骰出 6 点，持续 1 回合。'
        },
        {
          cardUid: 204,
          cardId: 21006,
          battleCost: 2,
          name: '夜幕降临',
          description: '所有对手下一回合视野受限且无法使用反击。',
          isTemp: true
        }
      ]
    },
    {
      playerId: '9920145',
      slot: 3,
      nick: '†升天超天酱†',
      heroId: 301,
      heroName: '超绝最可爱天使酱',
      hp: 12,
      maxHp: 12,
      gold: 99,
      attack: 1,
      defense: 4,
      handKnown: true,
      handCount: 6,
      cards: [
        {
          cardUid: 301,
          cardId: 10002,
          battleCost: 0,
          name: '直播互动',
          description: '获得观众打赏，星币增长 +15。'
        },
        {
          cardUid: 302,
          cardId: 10002,
          battleCost: 0,
          name: '直播互动',
          description: '获得观众打赏，星币增长 +15。'
        },
        {
          cardUid: 303,
          cardId: 20021,
          battleCost: 2,
          name: '网络狂热',
          description: '粉丝暴增，下一回合行动点数 +2。',
          purifyNum: 1
        },
        {
          cardUid: 304,
          cardId: 21014,
          battleCost: 1,
          name: '爱意光波',
          description: '治愈自身 3 点生命值，并解除所有负面状态。'
        },
        {
          cardUid: 305,
          cardId: 20007,
          battleCost: 3,
          name: '天使降临',
          description: '召唤奇迹，令所有玩家下一回合攻击力归零。'
        },
        {
          cardUid: 306,
          cardId: 21021,
          battleCost: 2,
          name: '精神药丸',
          description: '极度兴奋！本回合伤害提升 100%，下一回合眩晕。',
          isTemp: true
        }
      ]
    },
    {
      playerId: '8114002',
      slot: 4,
      nick: '神秘路人Alpha',
      heroId: 118,
      heroName: '阿尔',
      hp: 7,
      maxHp: 10,
      gold: 35,
      attack: 4,
      defense: 0,
      handKnown: false, // Hidden hand cards demonstrate obscured state!
      handCount: 3,
      cards: []
    }
  ]
}

import type { MerchantOffer } from "./api";
import { merchantProductText } from "./merchant-content";
import { KHR_PER_USD } from "./currency";

// Small on-device multinomial Naive Bayes model for broad shopping requests.
// Its training data is public vocabulary. No customer prompts are stored or sent to a model provider.
const examples = {
  meals: "hungry lunch dinner breakfast filling savory meal food rice pizza burger noodle sandwich chicken beef pork salad soup curry បាយ ម្ហូប អាហារ គុយទាវ",
  drinks: "thirsty refreshing beverage drink coffee tea latte juice water milk soda smoothie espresso mocha cocoa lemon shake កាហ្វេ ភេសជ្ជៈ តែ ទឹក",
  desserts: "sweet treat dessert snack cake icecream ice cream cookie chocolate donut waffle brownie pudding pastry bakery candy នំ បង្អែម ការ៉េម",
  devices: "tech electronic accessory gadget phone computer laptop wireless audio headphone earbud charger battery bluetooth usb cable keyboard speaker ទូរស័ព្ទ កុំព្យូទ័រ",
};
type Topic = keyof typeof examples;
const topics = Object.keys(examples) as Topic[];
const words = (s: string) => (s.toLowerCase().normalize().match(/[\p{L}\p{M}\d]+/gu) ?? [])
  .map(w => w.length > 4 && w.endsWith("s") ? w.slice(0, -1) : w);
const training = topics.map(topic => {
  const tokens = words(examples[topic]);
  const frequencies = new Map<string, number>();
  for (const word of tokens) frequencies.set(word, (frequencies.get(word) ?? 0) + 1);
  return { topic, frequencies, size: tokens.length };
});
const vocabulary = new Set(training.flatMap(m => [...m.frequencies.keys()]));

function predict(tokens: string[]): Topic | undefined {
  const features = tokens.filter(w => vocabulary.has(w));
  if (!features.length) return;
  const scores = training.map(m => ({
    topic: m.topic,
    score: features.reduce((score, w) => score + Math.log(((m.frequencies.get(w) ?? 0) + 0.2) /
      (m.size + 0.2 * vocabulary.size)), 0),
  }));
  return scores.sort((a, b) => b.score - a.score)[0].topic;
}

const stop = new Set(words("i am i'm a some for have find look looking like get show me give want would please can could need suggest recommend suggestions what is are the my buy order budget below under within up to less than max maximum dollars usd khr dollar anything something today compare these them those price prices cheapest cheap cheaper affordable best lowest first sort by available open now only options option other more or and with from ឬ shop shopping product products item items you got any food grabfood grabexpress express សូម រក ក្រោម តម្លៃ ប្រៀបធៀប ថោក រៀល ដុល្លារ បន្ថែម"));
const broad = new Set(words("hungry lunch dinner breakfast filling savory meal thirsty beverage refreshing drink treat sweet dessert snack tech accessory electronic gadget អាហារ ភេសជ្ជៈ បង្អែម"));
export type ShoppingQuery = {
  terms: string[];
  topic?: Topic;
  service?: string;
  ceiling?: number;
  compare: boolean;
  alternatives: boolean;
  page: number;
};

export function understand(text: string, previous?: ShoppingQuery): ShoppingQuery {
  const normalized = text.trim().toLowerCase().replace(/[០-៩]/g, n => String(n.charCodeAt(0) - 0x17e0))
    .replace(/(\d),(?=\d{3})/g, "$1").replace(/i['’]m/g, "i am").replace(/ដុល្លារ/g, "usd");
  const budget = normalized.match(/(?:under|below|less than|up to|within|budget(?: of)?|max(?:imum)?|ក្រោម|<|[$៛])\s*[$៛]?\s*(\d+(?:\.\d+)?)\s*(?:riel|khr|រៀល|៛|dollars?|usd|\$)?|(\d+(?:\.\d+)?)\s*(?:riel|khr|រៀល|៛|dollars?|usd|\$)/);
  const rate = budget && /riel|khr|រៀល|៛/.test(budget[0]) ? KHR_PER_USD : 1;
  const amount = budget ? Number(budget[1] ?? budget[2]) / rate : undefined;
  const ceiling = budget && amount != null && /^(under|below|less than|ក្រោម|<)/.test(budget[0])
    ? (Math.ceil(amount * 100 - 1e-8) - 1) / 100 : amount;
  const tokens = words(budget ? normalized.replace(budget[0], "") : normalized);
  const terms = [...new Set(tokens.filter(w => !stop.has(w) && !broad.has(w)))];
  const topic = predict(tokens.filter(w => broad.has(w)));
  const service = /grabexpress|\bexpress\b/.test(normalized) ? "GrabExpress" :
    /grabfood|\bfood\b/.test(normalized) || (topic && topic !== "devices") ? "GrabFood" : undefined;
  const follow = !!previous && !terms.length && !topic;
  const compare = /compare|cheap|affordable|lowest|ប្រៀបធៀប|ថោក/.test(normalized);
  return {
    terms: follow ? previous.terms : terms,
    topic: follow ? previous.topic : topic,
    service: service ?? (follow ? previous.service : undefined),
    ceiling: ceiling ?? (follow ? previous.ceiling : undefined),
    compare: compare || (follow && previous.compare),
    alternatives: follow ? previous.alternatives : /\bor\b|ឬ/.test(normalized) || (compare && /\band\b/.test(normalized)),
    page: follow && /more|other|បន្ថែម/.test(normalized) ? previous.page + 1 : 0,
  };
}

export function matchProducts(catalogue: MerchantOffer[], query: ShoppingQuery) {
  const eligible = catalogue.filter(o => o.merchant.isOpen !== false && o.stock !== 0 &&
    (!query.service || o.merchant.service === query.service) && (query.ceiling == null || o.price <= query.ceiling));
  const docs = eligible.map(offer => {
    const translated = merchantProductText(offer.title, offer.description, offer.merchant.service, "km");
    const title = words(offer.title);
    if (translated.title !== offer.title) title.push(...words(translated.title));
    const tokens = [...title, ...title, ...words(offer.description)];
    const content = [...tokens, ...words(offer.merchant.businessName)];
    if (translated.description !== offer.description) content.push(...words(translated.description));
    return { offer, topic: predict(tokens), content, title };
  });
  // Inverse document frequency gives rarer search terms more influence than common ones.
  const hitsTerm = (word: string, term: string) =>
    word === term || (term.length >= 3 && word.startsWith(term)) || (/[\u1780-\u17ff]/.test(term) && word.includes(term));
  const weights = query.terms.map(term => {
    const hits = docs.filter(d => d.content.some(w => hitsTerm(w, term))).length;
    return Math.log((1 + docs.length) / (1 + hits)) + 1;
  });
  const ranked = docs.flatMap(doc => {
    if (query.topic && doc.topic !== query.topic) return [];
    let score = 0;
    for (const [i, term] of query.terms.entries()) {
      const matches = doc.content.filter(w => hitsTerm(w, term)).length;
      if (!matches && !query.alternatives) return [];
      score += weights[i] * (Math.log(1 + matches) + (doc.title.includes(term) ? 1 : 0));
    }
    if (query.terms.length && !score) return [];
    return [{ offer: doc.offer, score }];
  });
  ranked.sort((a, b) => query.compare ? a.offer.price - b.offer.price || b.score - a.score :
    b.score - a.score || a.offer.price - b.offer.price);
  const offset = query.page * 4;
  return { total: ranked.length, hasMore: ranked.length > offset + 4,
    offers: ranked.slice(offset, offset + 4).map(row => row.offer) };
}

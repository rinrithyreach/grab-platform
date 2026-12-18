import type { MerchantServiceKind } from "./api";
import type { Lang } from "./settings-script";

// These are the English sample GrabFood listings already published in the local database.
// Match the description as well as the title so edited merchant copy is never replaced by stale text.
const SAMPLE_FOOD: Record<string, { en: string; title: string; description: string }> = {
  "Chocolate Lava Cake": {
    en: "Warm chocolate cake with a molten centre and vanilla ice cream.",
    title: "នំសូកូឡាហូរខាងក្នុង",
    description: "នំសូកូឡាក្ដៅ មានសូកូឡារាវនៅកណ្ដាល និងការ៉េមវ៉ានីឡា។",
  },
  "Chicken Fried Rice": {
    en: "Jasmine rice fried with chicken, egg, vegetables and soy.",
    title: "បាយឆាមាន់",
    description: "បាយម្លិះឆាជាមួយសាច់មាន់ ស៊ុត បន្លែ និងទឹកស៊ីអ៊ីវ។",
  },
  "Khmer Pork & Rice (Bai Sach Chrouk)": {
    en: "Grilled marinated pork over broken rice with pickles and egg.",
    title: "បាយសាច់ជ្រូក",
    description: "សាច់ជ្រូកប្រឡាក់អាំងលើបាយកិន ជាមួយជ្រក់ និងស៊ុត។",
  },
  "Pepperoni Pizza": {
    en: "Loaded with pepperoni and mozzarella, baked until crispy.",
    title: "ភីហ្សាផេបភើរ៉ូនី",
    description: "ភីហ្សាដាក់សាច់ផេបភើរ៉ូនី និងឈីសម៉ូហ្សារ៉េឡា ដុតរហូតក្រួយ។",
  },
  "Margherita Pizza": {
    en: "Tomato sauce, mozzarella and fresh basil on a thin crust.",
    title: "ភីហ្សាម៉ាហ្គារីតា",
    description: "ទឹកជ្រលក់ប៉េងប៉ោះ ឈីសម៉ូហ្សារ៉េឡា និងជីរនាងវងស្រស់លើនំស្ដើង។",
  },
  "Fresh Garden Salad Bowl": {
    en: "Mixed greens, cucumber, cherry tomatoes, avocado and lime dressing.",
    title: "សាឡាត់បន្លែស្រស់",
    description: "បន្លែបៃតងចម្រុះ ត្រសក់ ប៉េងប៉ោះតូច ផ្លែប័រ និងទឹកសាឡាត់ក្រូចឆ្មារ។",
  },
  "Stir-fried Lo Mein": {
    en: "Wok-tossed egg noodles with vegetables and soy-garlic sauce.",
    title: "មីឆាឡូម៉ីន",
    description: "មីពងឆាក្នុងខ្ទះជាមួយបន្លែ និងទឹកជ្រលក់ស៊ីអ៊ីវខ្ទឹមស។",
  },
  "Beef Noodle Soup": {
    en: "Slow-cooked beef broth with rice noodles, herbs and tender beef slices.",
    title: "គុយទាវសាច់គោ",
    description: "ទឹកស៊ុបសាច់គោរំងាស់យូរ ជាមួយគុយទាវ ជីរ និងសាច់គោទន់។",
  },
  "Crispy Chicken Burger": {
    en: "Crunchy fried chicken fillet with spicy mayo and pickles.",
    title: "ប៊ឺហ្គឺមាន់បំពងក្រួយ",
    description: "សាច់មាន់បំពងក្រួយជាមួយម៉ាយ៉ូហឹរ និងត្រសក់ជ្រក់។",
  },
  "Classic Beef Burger": {
    en: "Grilled beef patty, cheddar, lettuce, tomato and house sauce on a toasted bun.",
    title: "ប៊ឺហ្គឺសាច់គោបែបបុរាណ",
    description: "សាច់គោអាំង ឈីសឆេដដា សាឡាត់ ប៉េងប៉ោះ និងទឹកជ្រលក់ពិសេសក្នុងនំប៉័ងអាំង។",
  },
};

// The six sample restaurants that backend/Services/SampleCatalog.cs seeds into SQL: [title, English description, Khmer title, Khmer description].
// The same pairing rule applies: an edited description falls back to the merchant's own text.
const SEEDED_FOOD: [string, string, string, string][] = [
  ["Beef Noodle Soup", "Slow-cooked broth, rice noodles, herbs", "គុយទាវសាច់គោ", "ទឹកស៊ុបរំងាស់យូរ គុយទាវ និងជីរ"],
  ["Stir-fried Noodles", "Egg noodles, vegetables, soy glaze", "មីឆា", "មីពង បន្លែ និងទឹកស៊ីអ៊ីវ"],
  ["Pork Dumplings (8)", "Pan-fried, with chili vinegar", "នំប៉ាវចៀនសាច់ជ្រូក (៨)", "ចៀនក្នុងខ្ទះ ជាមួយទឹកខ្មេះម្ទេស"],
  ["Iced Lemon Tea", "Fresh lemon, lightly sweet", "តែក្រូចឆ្មាទឹកកក", "ក្រូចឆ្មាស្រស់ ផ្អែមល្មម"],
  ["Classic Cheeseburger", "Beef patty, cheddar, pickles", "ឈីសប៊ឺហ្គឺ", "សាច់គោ ឈីស និងត្រសក់ជ្រក់"],
  ["Crispy Chicken Burger", "Buttermilk chicken, slaw", "ប៊ឺហ្គឺសាច់មាន់បំពង", "សាច់មាន់បំពងស្រួយ និងសាឡាត់ស្ពៃ"],
  ["Loaded Fries", "Cheese sauce, spring onion", "ដំឡូងបំពងឈីស", "ទឹកជ្រលក់ឈីស និងស្លឹកខ្ទឹម"],
  ["Vanilla Milkshake", "Thick and creamy", "មីលសេកវ៉ានីឡា", "ខាប់ និងក្រៀម"],
  ["Grilled Pork Rice", "Charcoal pork, pickles, egg", "បាយសាច់ជ្រូក", "សាច់ជ្រូកអាំងធ្យូង ជ្រក់ និងពង"],
  ["Shrimp Fried Rice", "Wok-fried with garlic", "បាយឆាបង្គា", "ឆាជាមួយខ្ទឹមស"],
  ["Chicken Curry Rice", "Mild coconut curry", "បាយការីសាច់មាន់", "ការីខ្ទិះដូង មិនសូវហឹរ"],
  ["Fresh Coconut", "Served chilled", "ដូងស្រស់", "ក្លាសេ"],
  ["Margherita", "Tomato, mozzarella, basil", "ភីហ្សាម៉ាហ្គារីតា", "ប៉េងប៉ោះ ឈីសម៉ូហ្សារ៉ែឡា និងជីរនាងវង"],
  ["Pepperoni", "Double pepperoni, oregano", "ភីហ្សាប៉េប៉េរ៉ូនី", "ប៉េប៉េរ៉ូនីទ្វេដង"],
  ["Garlic Bread", "Toasted, herb butter", "នំបុ័ងខ្ទឹមស", "អាំង ជាមួយប៊័រជីរ"],
  ["Brown Sugar Bubble Tea", "Fresh milk, tapioca pearls. Full sugar unless you choose less.", "តែទឹកដោះគោស្ករត្នោត", "ទឹកដោះគោស្រស់ និងគ្រាប់ត្ងៃ។ ស្ករពេញ លើកលែងតែអ្នកជ្រើសតិចជាងនេះ។"],
  ["Chocolate Cupcake", "Ganache frosting", "នំខាប់ខេកសូកូឡា", "ក្រែមសូកូឡា"],
  ["Mango Sticky Rice", "Coconut cream, ripe mango", "បាយដំណើបស្វាយ", "ខ្ទិះដូង និងស្វាយទុំ"],
  ["Chicken Caesar Salad", "Romaine, parmesan, croutons", "សាឡាត់សាច់មាន់", "សាឡាដ ឈីស និងនំបុ័ងស្រួយ"],
  ["Salmon Poke Bowl", "Rice, avocado, edamame", "បាយត្រីសាលម៉ុន", "បាយ ផ្លែប័រ និងសណ្ដែក"],
  ["Berry Smoothie", "No added sugar", "ទឹកក្រឡុកផ្លែប៊ឺរី", "គ្មានស្ករបន្ថែម"],
];
const SEEDED_BY_KEY = new Map(SEEDED_FOOD.map(([title, en, km, kmDescription]) => [`${title}\n${en}`, { title: km, description: kmDescription }]));
const SEEDED_TITLES = new Map(SEEDED_FOOD.map(([title, , km]) => [title, km]));

/** Khmer names for the store categories the sample restaurants use. */
const CATEGORY_KM: Record<string, string> = {
  "Noodles": "មី និងគុយទាវ",
  "Burgers": "ប៊ឺហ្គឺ",
  "Rice dishes": "មុខម្ហូបបាយ",
  "Pizza": "ភីហ្សា",
  "Desserts & Drinks": "បង្អែម និងភេសជ្ជៈ",
  "Healthy": "អាហារសុខភាព",
};

export function translatedSearch(query: string): string[] {
  const titles = [...Object.entries(SAMPLE_FOOD).map(([title, item]) => [title, item.title] as const), ...SEEDED_TITLES];
  return [...new Set(titles.filter(([, km]) => km.includes(query)).map(([title]) => title))].slice(0, 4);
}

export function merchantProductText(title: string, description: string, service: MerchantServiceKind, lang: Lang) {
  if (service !== "GrabFood" || lang !== "km") return { title, description };
  const translation = SAMPLE_FOOD[title];
  if (translation && description === translation.en) return { title: translation.title, description: translation.description };
  return SEEDED_BY_KEY.get(`${title}\n${description}`) ?? { title, description };
}

export function merchantProductTitle(title: string, lang: Lang, service?: MerchantServiceKind) {
  return lang === "km" && (!service || service === "GrabFood") ? SAMPLE_FOOD[title]?.title ?? SEEDED_TITLES.get(title) ?? title : title;
}

export function merchantBusinessDescription(name: string, description: string, service: MerchantServiceKind, lang: Lang) {
  return service === "GrabFood" && lang === "km" && name === "Aeon Mart" && description === "Aeon Mart Foods"
    ? "អាហារពី Aeon Mart" : description;
}

/** A store category in the reader's language (unknown categories stay as the merchant wrote them). */
export function merchantCategory(category: string, lang: Lang) {
  return lang === "km" ? CATEGORY_KM[category] ?? category : category;
}

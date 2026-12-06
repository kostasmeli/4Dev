//! The "Grant item" editor's data and rules (no UI): the WEB catalog (`items.json`, `magic.json`, icons), the legality
//! filtering that mirrors the Map server's `ValidateItemGrant` (the server stays the authority), and the packet values.
use serde_json::{Value, json};
use std::{
    collections::HashMap,
    path::{Path, PathBuf},
};

// The server's limits (MapService.Craft.cs / MapService.ItemGrant.cs).
pub const ITEM_LEVEL_MAX: u8 = 24;
pub const MIN_GLOW_LEVEL: u8 = 17;
pub const GLOW_MAX: u8 = 39; // glow 1..=IeCount-1 (40)
pub const GEM_MAX: u8 = 5;
pub const MAGIC_SLOTS: usize = 6;
pub const MAX_TITLE: usize = 256 - 8;
pub const MAX_TEXT: usize = 2048 - 8;
const KIND_BACK: u8 = 19; // cloak
const KIND_NO_GLOW: u8 = 90;
const TYPE_COSTUME: u8 = 17;
pub const DEFAULT_TITLE: &str = "GM delivery";

#[derive(Clone, Debug, Default)]
pub struct ItemInfo {
    pub id: u16,
    pub name: String,
    pub ty: u8,
    pub kind: u8,
    pub icon: Option<u32>,
    pub level: u8,
    pub desc: String,
    pub stack: u8,
    pub refine: u8,
    pub grade: bool,
    pub magic: bool,
    /// TITEMCHART fRevision, fMRevision, fAtRate, fMAtRate (the server's `ItemTemplate.Revision[0..3]`).
    pub rev: [f32; 4],
    /// dwClassID: which classes may use it (bit 0..5, see `CLASS_NAMES`); 0 = not restricted.
    pub cls: u32,
}
impl ItemInfo {
    pub fn max_count(&self) -> u8 {
        self.stack.max(1)
    }
    /// Why glow cannot be set at this upgrade level (None = allowed). Mirrors IkChgGradeEffect.
    pub fn glow_blocked(&self, level: u8) -> Option<&'static str> {
        if self.kind == KIND_BACK || self.kind == KIND_NO_GLOW {
            Some("This kind of item (a cloak or similar) cannot get a glow.")
        } else if level < MIN_GLOW_LEVEL && self.ty != TYPE_COSTUME {
            Some("Glow needs the item to be upgraded to +17 or higher.")
        } else {
            None
        }
    }
}

/// The in-game number of a stored option value, exactly `Item.MagicValue` on the server (Item.cs): `max(WORD(revision * value *
/// wMaxValue) / 100, 1)` with float arithmetic and the float to WORD truncation; revision is 1.0 when bRvType is 0, else the item's
/// `Revision[bRvType-1]`.
pub fn game_value(item: &ItemInfo, m: &MagicInfo, value: u16) -> u16 {
    let revision = revision(item, m);
    let product = revision * value as f32 * m.max_value as f32;
    let word = (product as i32) as u16;
    (word / 100).max(1)
}
fn revision(item: &ItemInfo, m: &MagicInfo) -> f32 {
    if m.rv_type != 0 && (m.rv_type as usize) <= item.rev.len() { item.rev[m.rv_type as usize - 1] } else { 1.0 }
}
/// False when the item's revision for this option is 0: it can be granted but always shows 1 in game.
pub fn has_effect(item: &ItemInfo, m: &MagicInfo) -> bool {
    revision(item, m) > 0.0
}
/// The smallest stored value that shows at least `game` in game (for typing the in-game number), within 1..=max.
pub fn stored_for_game(item: &ItemInfo, m: &MagicInfo, game: u16) -> u16 {
    (1..=m.max.max(1)).find(|&v| game_value(item, m, v) >= game).unwrap_or(m.max.max(1))
}

/// Glow effect names from the client enum TITEMGRADEEFFECT_TYPE (Lib/Own/TProtocol/include/NetCode.h:2317); 18.. are IE_E1..IE_E22,
/// which have no client name. Client quirks (Client/TClient/TClientItem.cpp GetGradeVISUAL, CTChart::InitTITEMGRADEVISUAL): on gear
/// (+17..+24) the skin switch has no case for IE_E2 and IE_E13, so they fall to skin 0 (the plain low-grade look); on costumes and
/// cloaks E2/E13 map to skins 38/49, whose texture the loader never sets (undefined). The loader's missing `break` after the cases for
/// E1 and E8 gives them the texture of E3 and E9.
pub fn glow_label(n: u8) -> String {
    const NAMES: [&str; 18] = ["None", "Sea", "Fire", "Lightning", "Ice", "Black", "Pink", "Storm", "Nature", "Magma", "Neon green", "Magic ice", "Magic blue", "Shiny pink", "Magic pink", "Gold", "Abyss", "QT pink"];
    match n {
        0..=17 => NAMES[n as usize].to_owned(),
        19 | 30 => format!("Effect E{} (unreliable)", n - 17),
        18 => "Effect E1 (looks like E3)".to_owned(),
        25 => "Effect E8 (looks like E9)".to_owned(),
        _ => format!("Effect E{}", n - 17),
    }
}

pub const CLASS_NAMES: [&str; 6] = ["Warrior", "Night Walker", "Archer", "Magician", "Priest", "Evocator"];

/// The item picker's filters (all optional).
#[derive(Clone, Debug, PartialEq)]
pub struct Filters {
    pub text: String,
    pub category: Option<u8>,
    pub kind: Option<u8>,
    pub class: Option<u8>,
    pub min_level: u8,
    pub max_level: u8,
    pub grade: bool,
    pub magic: bool,
    pub stack: bool,
}
impl Default for Filters {
    fn default() -> Self {
        Self { text: String::new(), category: None, kind: None, class: None, min_level: 0, max_level: 255, grade: false, magic: false, stack: false }
    }
}
impl Filters {
    pub fn matches(&self, i: &ItemInfo) -> bool {
        let q = self.text.trim().to_lowercase();
        (q.is_empty() || q.parse::<u16>().is_ok_and(|id| id == i.id) || i.name.to_lowercase().contains(&q))
            && self.category.is_none_or(|c| c == i.ty)
            && self.kind.is_none_or(|k| k == i.kind)
            && self.class.is_none_or(|c| i.cls == 0 || i.cls & (1 << c) != 0)
            && (self.min_level..=self.max_level).contains(&i.level)
            && (!self.grade || i.grade)
            && (!self.magic || i.magic)
            && (!self.stack || i.max_count() > 1)
    }
}

#[derive(Clone, Debug, Default)]
pub struct MagicInfo {
    pub id: u8,
    pub name: String,
    pub max: u16,
    pub kinds: Vec<u8>,
    pub excl: u8,
    pub rare: bool,
    pub magic: bool,
    /// wMaxValue and bRvType: with the item's revision they give the number shown in game.
    pub max_value: u16,
    pub rv_type: u8,
    /// bOptionKind: an attack/armour style option that blocks upgrade level and gems on the item.
    pub option_kind: bool,
}
impl MagicInfo {
    /// A short tag for the dropdown: options the game never rolls on its own, or only on rare items.
    pub fn tag(&self) -> &'static str {
        match (self.magic, self.rare) {
            (true, _) => "",
            (false, true) => " (rare only)",
            (false, false) => " (special)",
        }
    }
}

#[derive(Default)]
pub struct Data {
    pub dir: PathBuf,
    pub items: Vec<ItemInfo>,
    index: HashMap<u16, usize>,
    pub magic: Vec<MagicInfo>,
    pub type_names: HashMap<u8, String>,
    /// Item types present, with names, for the category filter (named ones by id, then "Other (type N)").
    pub categories: Vec<(u8, String)>,
    /// Every item kind present with its readable name, and the kinds present per item type (the Kind filter).
    pub kinds: Vec<(u8, String)>,
    kinds_by_type: HashMap<u8, Vec<(u8, String)>>,
}
/// The n-th "Type : X" line of an item description (the client's own wording): 0 = category-like, 1 = the finer kind.
fn desc_type(desc: &str, n: usize) -> Option<&str> {
    desc.lines().filter_map(|l| l.strip_prefix("Type : ")).nth(n).map(str::trim).filter(|s| !s.is_empty())
}
/// Readable names for the weapon/armour/accessory kinds, from the client enum TITEM_KIND (Lib/Own/TProtocol/include/NetCode.h:1182);
/// only a fallback for kinds whose items carry no "Type :" description line.
fn ik_name(kind: u8) -> Option<&'static str> {
    const NAMES: [&str; 26] = ["", "One-handed weapon", "Left-hand weapon", "Two-handed weapon", "Chakram", "Axe", "Bow", "Crossbow", "Wand", "Sceptre", "Vajra", "Magic shield", "Shield", "Cloth armour", "Uniform", "Light leather armour", "Heavy leather armour", "Light armour", "Heavy armour", "Cloak", "Necklace", "Ring", "Orb", "Pet", "Arrow", "Bolt"];
    NAMES.get(kind as usize).copied().filter(|n| !n.is_empty())
}
fn num(v: &Value, key: &str) -> u64 {
    v.get(key).and_then(Value::as_u64).unwrap_or(0)
}
impl Data {
    /// Loads `items.json` and `magic.json` (and the optional `meta.json` type names) from the WEB/public folder.
    pub fn load(dir: &Path) -> Result<Data, String> {
        let read = |name: &str| {
            std::fs::read_to_string(dir.join(name))
                .map_err(|e| format!("{}: {e}", dir.join(name).display()))
        };
        let mut data = Data::parse(&read("items.json")?, &read("magic.json")?)?;
        data.dir = dir.to_owned();
        if let Ok(meta) = read("meta.json").and_then(|s| serde_json::from_str::<Value>(&s).map_err(|e| e.to_string())) {
            if let Some(types) = meta.get("types").and_then(Value::as_object) {
                data.type_names = types
                    .iter()
                    .filter_map(|(k, v)| Some((k.parse().ok()?, v.as_str()?.to_owned())))
                    .collect();
            }
        }
        data.refresh_categories(); // after meta.json: the names come from it
        Ok(data)
    }
    pub fn parse(items: &str, magic: &str) -> Result<Data, String> {
        let items: Value = serde_json::from_str(items).map_err(|e| format!("items.json: {e}"))?;
        let magic: Value = serde_json::from_str(magic).map_err(|e| format!("magic.json: {e}"))?;
        let mut data = Data::default();
        for v in items.as_array().ok_or("items.json: expected an array")? {
            let ed = v.get("ed");
            let det = v.get("det");
            let ed_num = |k: &str| ed.map(|e| num(e, k)).unwrap_or(0);
            let info = ItemInfo {
                id: num(v, "id") as u16,
                name: v.get("name").and_then(Value::as_str).unwrap_or("").to_owned(),
                ty: num(v, "type") as u8,
                // The server's kind (ed) wins over the client's TItem.tcd kind.
                kind: if ed.is_some() { ed_num("kind") as u8 } else { num(v, "kind") as u8 },
                icon: v.get("iconBest").and_then(Value::as_u64).map(|n| n as u32),
                level: det.map(|d| num(d, "level")).unwrap_or(0) as u8,
                desc: det.and_then(|d| d.get("desc")).and_then(Value::as_str).unwrap_or("").to_owned(),
                stack: ed_num("stack").clamp(1, 255) as u8,
                refine: ed_num("refine") as u8,
                grade: ed_num("grade") != 0,
                magic: ed_num("magic") != 0,
                rev: {
                    let r = ed.and_then(|e| e.get("rev")).and_then(Value::as_array);
                    let at = |i: usize| r.and_then(|a| a.get(i)).and_then(Value::as_f64).unwrap_or(0.0) as f32;
                    [at(0), at(1), at(2), at(3)]
                },
                cls: det.map(|d| num(d, "cls")).unwrap_or(0) as u32,
            };
            data.index.insert(info.id, data.items.len());
            data.items.push(info);
        }
        for v in magic.as_array().ok_or("magic.json: expected an array")? {
            data.magic.push(MagicInfo {
                id: num(v, "id") as u8,
                name: v.get("name").and_then(Value::as_str).unwrap_or("").to_owned(),
                max: num(v, "max") as u16,
                kinds: v
                    .get("kinds")
                    .and_then(Value::as_array)
                    .map(|a| a.iter().filter_map(|k| k.as_u64().map(|k| k as u8)).collect())
                    .unwrap_or_default(),
                excl: num(v, "excl") as u8,
                rare: num(v, "rare") != 0,
                max_value: num(v, "maxValue") as u16,
                rv_type: num(v, "rvType") as u8,
                magic: num(v, "magic") != 0,
                option_kind: num(v, "optionKind") != 0,
            });
        }
        if !data.magic.is_empty() && data.magic.iter().all(|m| m.max_value == 0) {
            return Err("magic.json has no maxValue: it was made by an older extract. Re-run `pnpm extract` in WEB.".into());
        }
        data.refresh_categories();
        Ok(data)
    }
    pub fn item(&self, id: u16) -> Option<&ItemInfo> {
        self.index.get(&id).map(|&i| &self.items[i])
    }
    pub fn magic(&self, id: u8) -> Option<&MagicInfo> {
        self.magic.iter().find(|m| m.id == id)
    }
    pub fn icon_path(&self, icon: u32) -> PathBuf {
        self.dir.join("icons").join(format!("{icon}.png"))
    }
    /// Item indexes matching the filters, in catalog order.
    pub fn filter(&self, f: &Filters) -> Vec<usize> {
        self.items.iter().enumerate().filter(|(_, i)| f.matches(i)).map(|(n, _)| n).collect()
    }
    /// Computes the category and kind lists once per load (not per frame). Categories are named from meta.json (the client's
    /// TITEM_TYPE); a type it lacks is named by the client's own item descriptions when every item of the type agrees, else "Other
    /// (type N)", listed last. Kinds are named by the most common second "Type : X" line of their items' descriptions.
    fn refresh_categories(&mut self) {
        let mut types: Vec<u8> = self.items.iter().map(|i| i.ty).collect();
        types.sort_unstable();
        types.dedup();
        let (mut named, mut other) = (vec![], vec![]);
        for t in types {
            if let Some(n) = self.type_names.get(&t) {
                named.push((t, n.clone()));
                continue;
            }
            let labels: std::collections::BTreeSet<&str> = self.items.iter().filter(|i| i.ty == t).filter_map(|i| desc_type(&i.desc, 0)).collect();
            if labels.len() == 1 {
                named.push((t, labels.into_iter().next().unwrap().to_owned()));
            } else {
                other.push((t, format!("Other (type {t})")));
            }
        }
        named.extend(other);
        self.categories = named;

        let mut votes: HashMap<u8, HashMap<&str, usize>> = HashMap::new();
        for i in &self.items {
            if let Some(l) = desc_type(&i.desc, 1) {
                *votes.entry(i.kind).or_default().entry(l).or_default() += 1;
            }
        }
        let mut names: HashMap<u8, String> = HashMap::new();
        let mut present: Vec<u8> = self.items.iter().map(|i| i.kind).collect();
        present.sort_unstable();
        present.dedup();
        for k in &present {
            let best = votes.get(k).and_then(|v| v.iter().max_by(|a, b| a.1.cmp(b.1).then(b.0.cmp(a.0)))).map(|(l, _)| (*l).to_owned());
            names.insert(*k, best.or_else(|| ik_name(*k).map(str::to_owned)).unwrap_or_else(|| format!("Kind {k}")));
        }
        names.insert(0, "No kind".into());
        // Two kinds with the same label (for example the four "Companion Skill" kinds) get their number added.
        let mut count: HashMap<String, usize> = HashMap::new();
        for n in names.values() {
            *count.entry(n.clone()).or_default() += 1;
        }
        let label = |k: u8| if count[&names[&k]] > 1 { format!("{} (kind {k})", names[&k]) } else { names[&k].clone() };
        self.kinds = present.iter().map(|&k| (k, label(k))).collect();
        self.kinds_by_type.clear();
        for i in &self.items {
            let list = self.kinds_by_type.entry(i.ty).or_default();
            if !list.iter().any(|(k, _)| *k == i.kind) {
                list.push((i.kind, label(i.kind)));
            }
        }
        for l in self.kinds_by_type.values_mut() {
            l.sort_by_key(|(k, _)| *k);
        }
    }
    /// The kinds to offer for a category (all kinds when none is chosen).
    pub fn kinds_for(&self, category: Option<u8>) -> &[(u8, String)] {
        match category {
            None => &self.kinds,
            Some(t) => self.kinds_by_type.get(&t).map(Vec::as_slice).unwrap_or(&[]),
        }
    }
    pub fn category_name(&self, ty: u8) -> String {
        self.categories.iter().find(|c| c.0 == ty).map(|c| c.1.clone()).unwrap_or_else(|| format!("Type {ty}"))
    }
    pub fn kind_name(&self, kind: u8) -> String {
        self.kinds.iter().find(|c| c.0 == kind).map(|c| c.1.clone()).unwrap_or_else(|| format!("Kind {kind}"))
    }
}

#[derive(Clone, Debug, PartialEq)]
pub struct GrantState {
    pub group: u8,
    pub target: String,
    pub item: Option<u16>,
    pub count: u8,
    pub level: u8,
    pub glow: u8,
    pub gem: u8,
    pub refine: u8,
    pub magic: [u8; MAGIC_SLOTS],
    pub value: [u16; MAGIC_SLOTS],
    pub title: String,
    pub message: String,
}
impl Default for GrantState {
    fn default() -> Self {
        Self {
            group: 1,
            target: String::new(),
            item: None,
            count: 1,
            level: 0,
            glow: 0,
            gem: 0,
            refine: 0,
            magic: [0; MAGIC_SLOTS],
            value: [0; MAGIC_SLOTS],
            title: DEFAULT_TITLE.into(),
            message: String::new(),
        }
    }
}
impl GrantState {
    /// Chooses an item and resets everything that depended on the old one.
    pub fn set_item(&mut self, id: u16) {
        *self = Self {
            group: self.group,
            target: std::mem::take(&mut self.target),
            title: std::mem::take(&mut self.title),
            message: std::mem::take(&mut self.message),
            item: Some(id),
            ..Self::default()
        };
    }
    fn chosen<'a>(&self, data: &'a Data) -> Vec<(usize, &'a MagicInfo)> {
        self.magic
            .iter()
            .enumerate()
            .filter_map(|(slot, &id)| data.magic(id).map(|m| (slot, m)))
            .collect()
    }
    /// An option on the item that blocks upgrade level and gems (the craft code's `hasOptionKind`).
    pub fn option_blocks_upgrade(&self, data: &Data) -> bool {
        self.chosen(data).iter().any(|(_, m)| m.option_kind)
    }
    /// The options the slot may offer: legal for the item's kind, not already on another slot, not in another slot's
    /// exclusion group, and (with level or gem set) not an upgrade-blocking kind.
    pub fn legal_options<'a>(&self, data: &'a Data, slot: usize) -> Vec<&'a MagicInfo> {
        let Some(item) = self.item.and_then(|id| data.item(id)) else {
            return vec![];
        };
        if !item.magic {
            return vec![];
        }
        let others: Vec<&MagicInfo> = self.chosen(data).into_iter().filter(|(s, _)| *s != slot).map(|(_, m)| m).collect();
        let (useful, useless): (Vec<&MagicInfo>, Vec<&MagicInfo>) = data
            .magic
            .iter()
            .filter(|m| m.kinds.contains(&item.kind) && m.max > 0)
            .filter(|m| others.iter().all(|o| o.id != m.id && (m.excl == 0 || o.excl != m.excl)))
            .filter(|m| !(m.option_kind && (self.level > 0 || self.gem > 0)))
            .partition(|m| has_effect(item, m)); // options that do something on this item first
        [useful, useless].concat()
    }
    /// Picks (or clears with id 0) the option of a slot; a new option starts at its strongest value.
    pub fn set_option(&mut self, data: &Data, slot: usize, id: u8) {
        self.magic[slot] = id;
        self.value[slot] = data.magic(id).map(|m| m.max).unwrap_or(0);
    }
    /// Brings every field back inside what the item allows (after an edit): the UI calls this each frame.
    pub fn normalize(&mut self, data: &Data) {
        let Some(item) = self.item.and_then(|id| data.item(id)) else {
            return;
        };
        self.count = self.count.clamp(1, item.max_count());
        if !item.grade || self.option_blocks_upgrade(data) {
            self.level = 0;
            self.gem = 0;
        }
        self.level = self.level.min(ITEM_LEVEL_MAX);
        self.gem = self.gem.min(GEM_MAX);
        self.refine = self.refine.min(item.refine);
        if item.glow_blocked(self.level).is_some() {
            self.glow = 0;
        }
        self.glow = self.glow.min(GLOW_MAX);
        for slot in 0..MAGIC_SLOTS {
            let id = self.magic[slot];
            if id != 0 && !self.legal_options(data, slot).iter().any(|m| m.id == id) {
                self.set_option(data, slot, 0);
            }
            if let Some(m) = data.magic(self.magic[slot]) {
                self.value[slot] = self.value[slot].clamp(1, m.max.max(1));
            } else {
                self.value[slot] = 0;
            }
        }
    }
    /// The full check the server will make, as one message. Empty text fields and unknown items are reported too.
    pub fn validate(&self, data: &Data) -> Result<(), String> {
        if self.target.trim().is_empty() {
            return Err("Enter the character's name.".into());
        }
        let item = self.item.and_then(|id| data.item(id)).ok_or("Choose an item.")?;
        if self.count < 1 || self.count > item.max_count() {
            return Err(format!("Count must be 1 to {}.", item.max_count()));
        }
        if (self.level > 0 || self.gem > 0) && !item.grade {
            return Err("This item cannot be upgraded or take a gem.".into());
        }
        if self.level > ITEM_LEVEL_MAX || self.gem > GEM_MAX || self.refine > item.refine {
            return Err("Upgrade, gem or refine is above what this item allows.".into());
        }
        if self.glow != 0 {
            if let Some(why) = item.glow_blocked(self.level) {
                return Err(why.into());
            }
            if self.glow > GLOW_MAX {
                return Err(format!("Glow must be 0 to {GLOW_MAX}."));
            }
        }
        let mut seen: Vec<&MagicInfo> = vec![];
        for slot in 0..MAGIC_SLOTS {
            let (id, value) = (self.magic[slot], self.value[slot]);
            if id == 0 {
                if value != 0 {
                    return Err(format!("Option {} has a strength but no option.", slot + 1));
                }
                continue;
            }
            if !item.magic {
                return Err("This item cannot take magic options.".into());
            }
            let m = data.magic(id).ok_or(format!("Option {} is unknown.", slot + 1))?;
            if !m.kinds.contains(&item.kind) {
                return Err(format!("{} does not fit this kind of item.", m.name));
            }
            if value < 1 || value > m.max {
                return Err(format!("{} strength must be 1 to {}.", m.name, m.max));
            }
            if seen.iter().any(|o| o.id == m.id) {
                return Err(format!("{} is chosen twice.", m.name));
            }
            if m.excl != 0 && seen.iter().any(|o| o.excl == m.excl) {
                return Err(format!("{} cannot be combined with another option of its group.", m.name));
            }
            seen.push(m);
        }
        if (self.level > 0 || self.gem > 0) && seen.iter().any(|m| m.option_kind) {
            return Err("An upgraded or gemmed item cannot carry an attack/armour option.".into());
        }
        self.validate_text()
    }
    /// Recipient and mail text: the wire is Latin-1 and the server limits the lengths (in characters).
    fn validate_text(&self) -> Result<(), String> {
        if [&self.target, &self.title, &self.message].iter().any(|t| t.chars().any(|c| c as u32 > 0xFF)) {
            return Err("The name and the mail text may only use Latin-1 characters (no emoji or other scripts).".into());
        }
        if self.title.chars().count() > MAX_TITLE || self.message.chars().count() > MAX_TEXT {
            return Err(format!("Mail title is limited to {MAX_TITLE} and text to {MAX_TEXT} characters."));
        }
        Ok(())
    }
    /// The few checks possible without item data (the server checks the rest).
    pub fn validate_basic(&self) -> Result<(), String> {
        if self.target.trim().is_empty() {
            return Err("Enter the character's name.".into());
        }
        if self.item.unwrap_or(0) == 0 {
            return Err("Enter the item id.".into());
        }
        if self.count < 1 || self.level > ITEM_LEVEL_MAX || self.gem > GEM_MAX || self.glow > GLOW_MAX {
            return Err("Count, upgrade, gem or glow is outside its range.".into());
        }
        if (0..MAGIC_SLOTS).any(|i| (self.magic[i] == 0) != (self.value[i] == 0)) {
            return Err("Each option needs both an id and a strength.".into());
        }
        self.validate_text()
    }
    /// The values of the `itemgrant` command (field names of `catalog::commands`).
    pub fn values(&self) -> Value {
        let mut v = json!({
            "group": self.group, "target": self.target.trim(), "item_id": self.item.unwrap_or(0),
            "count": self.count, "level": self.level, "glow": self.glow, "gem": self.gem, "refine": self.refine,
            "title": self.title, "message": self.message,
        });
        for slot in 0..MAGIC_SLOTS {
            v[format!("magic{}", slot + 1)] = json!(self.magic[slot]);
            v[format!("value{}", slot + 1)] = json!(self.value[slot]);
        }
        v
    }
    /// One line for the confirmation: what will be sent to whom.
    pub fn summary(&self, data: &Data) -> String {
        let name = self.item.and_then(|id| data.item(id)).map(|i| i.name.as_str()).unwrap_or("(no item)");
        let mut parts = vec![format!("{}x {} (#{})", self.count, name, self.item.unwrap_or(0))];
        if self.level > 0 {
            parts.push(format!("+{}", self.level));
        }
        if self.glow > 0 {
            parts.push(format!("glow {}", self.glow));
        }
        if self.gem > 0 {
            parts.push(format!("gem {}", self.gem));
        }
        if self.refine > 0 {
            parts.push(format!("refine {}", self.refine));
        }
        let item = self.item.and_then(|id| data.item(id));
        for (slot, m) in self.chosen(data) {
            parts.push(match item {
                Some(i) => format!("{} {}", m.name, game_value(i, m, self.value[slot])),
                None => format!("{} {}", m.name, self.value[slot]),
            });
        }
        format!("{} to {}", parts.join(", "), self.target.trim())
    }
}

/// Every answer since the last send, as words: "Sent" wins if any World delivered it (the others only lacked the character),
/// otherwise each distinct result with how many Worlds gave it.
pub fn results_text(codes: &[u8]) -> Option<String> {
    if codes.is_empty() {
        return None;
    }
    if codes.contains(&0) {
        return Some(result_text(0).into());
    }
    let mut distinct: Vec<u8> = codes.to_vec();
    distinct.sort_unstable();
    distinct.dedup();
    Some(distinct.iter().map(|c| {
        let n = codes.iter().filter(|x| *x == c).count();
        if n > 1 { format!("{} (x{n} Worlds)", result_text(*c)) } else { result_text(*c).to_owned() }
    }).collect::<Vec<_>>().join(" "))
}

/// The server's answer in words (`CT_CMITEMGRANT_ACK`).
pub fn result_text(code: u8) -> &'static str {
    match code {
        0 => "Sent: the item is in the character's mailbox.",
        1 => "Character not online.",
        2 => "The server refused it: unknown item, or the item cannot take this upgrade or these options.",
        3 => "The server refused it: a value is out of range or the combination is not allowed.",
        4 => "The mail could not be saved; nothing was delivered.",
        _ => "The server failed to deliver it.",
    }
}

/// Where to look for WEB/public: `HAPPY_WEB_PUBLIC`, then the saved setting, then the repo's own `WEB/public`.
pub fn default_web_dir() -> PathBuf {
    if let Ok(p) = std::env::var("HAPPY_WEB_PUBLIC") {
        return p.into();
    }
    if let Some(p) = saved_web_dir() {
        return p;
    }
    Path::new(env!("CARGO_MANIFEST_DIR")).join("../../WEB/public")
}
fn settings_file() -> Option<PathBuf> {
    let base = std::env::var_os("APPDATA").or_else(|| std::env::var_os("XDG_CONFIG_HOME")).map(PathBuf::from).or_else(|| {
        std::env::var_os("HOME").map(|h| Path::new(&h).join(".config"))
    })?;
    Some(base.join("Happy").join("settings.json"))
}
fn saved_web_dir() -> Option<PathBuf> {
    let v: Value = serde_json::from_str(&std::fs::read_to_string(settings_file()?).ok()?).ok()?;
    v.get("web_public")?.as_str().map(PathBuf::from)
}
/// Remembers the WEB/public folder (`%APPDATA%\Happy\settings.json`). Passwords are never stored.
pub fn save_web_dir(dir: &Path) -> Result<(), String> {
    let file = settings_file().ok_or("No settings folder")?;
    std::fs::create_dir_all(file.parent().unwrap()).map_err(|e| e.to_string())?;
    std::fs::write(file, json!({"web_public": dir.to_string_lossy()}).to_string()).map_err(|e| e.to_string())
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::catalog;

    fn data() -> Data {
        // kinds: weapon (1) takes 1,2,3,4,7; cloak (19) takes 6; potion (7) takes nothing.
        let items = r#"[
          {"id":1000,"name":"Sword","type":1,"kind":1,"iconBest":5,"det":{"level":10},"ed":{"kind":1,"stack":1,"refine":5,"grade":1,"magic":1,"rare":1}},
          {"id":1001,"name":"Potion","type":7,"kind":7,"iconBest":null,"ed":{"kind":7,"stack":50,"refine":0,"grade":0,"magic":0,"rare":0}},
          {"id":1002,"name":"Cloak","type":2,"kind":19,"iconBest":null,"ed":{"kind":19,"stack":1,"refine":0,"grade":1,"magic":1,"rare":0}},
          {"id":1003,"name":"Costume","type":17,"kind":1,"iconBest":null,"ed":{"kind":1,"stack":1,"refine":0,"grade":0,"magic":0,"rare":0}},
          {"id":1004,"name":"Plain","type":0,"kind":0,"iconBest":null}
        ]"#;
        let magic = r#"[
          {"id":1,"name":"Strength","max":133,"maxValue":50,"kinds":[1],"excl":1,"rare":1,"magic":1,"optionKind":0},
          {"id":2,"name":"Skill","max":133,"maxValue":50,"kinds":[1],"excl":1,"rare":1,"magic":1,"optionKind":0},
          {"id":3,"name":"Endurance","max":100,"maxValue":50,"kinds":[1],"excl":2,"rare":1,"magic":1,"optionKind":0},
          {"id":7,"name":"Damage","max":202,"maxValue":50,"kinds":[1],"excl":0,"rare":1,"magic":1,"optionKind":1},
          {"id":6,"name":"Spirit","max":50,"maxValue":50,"kinds":[19],"excl":0,"rare":0,"magic":0,"optionKind":0}
        ]"#;
        Data::parse(items, magic).unwrap()
    }
    fn sword(d: &Data) -> GrantState {
        let mut s = GrantState { target: "Bob".into(), ..Default::default() };
        s.set_item(1000);
        s.normalize(d);
        s
    }
    fn ids(v: Vec<&MagicInfo>) -> Vec<u8> {
        v.iter().map(|m| m.id).collect()
    }

    #[test]
    fn options_are_filtered_by_item_kind() {
        let d = data();
        assert_eq!(ids(sword(&d).legal_options(&d, 0)), vec![1, 2, 3, 7]);
        let mut cloak = GrantState::default();
        cloak.set_item(1002);
        assert_eq!(ids(cloak.legal_options(&d, 0)), vec![6]);
        let mut potion = GrantState::default();
        potion.set_item(1001);
        assert!(potion.legal_options(&d, 0).is_empty());          // the item cannot take options at all
    }
    #[test]
    fn used_options_and_exclusion_groups_are_hidden_from_the_other_slots() {
        let d = data();
        let mut s = sword(&d);
        s.set_option(&d, 0, 1);                                    // Strength, group 1
        assert_eq!(ids(s.legal_options(&d, 1)), vec![3, 7]);       // not Strength itself, not Skill (same group)
        assert_eq!(ids(s.legal_options(&d, 0)), vec![1, 2, 3, 7]); // its own slot may still change it
        s.set_option(&d, 1, 3);
        assert_eq!(ids(s.legal_options(&d, 2)), vec![7]);
    }
    #[test]
    fn a_new_option_starts_at_its_maximum_and_strength_is_clamped() {
        let d = data();
        let mut s = sword(&d);
        s.set_option(&d, 0, 3);
        assert_eq!(s.value[0], 100);
        s.value[0] = 500;
        s.normalize(&d);
        assert_eq!(s.value[0], 100);
        s.value[0] = 0;
        s.normalize(&d);
        assert_eq!(s.value[0], 1);
        s.set_option(&d, 0, 0);
        assert_eq!((s.magic[0], s.value[0]), (0, 0));
    }
    #[test]
    fn upgrade_blocking_options_and_levels_exclude_each_other() {
        let d = data();
        let mut s = sword(&d);
        s.level = 5;
        assert_eq!(ids(s.legal_options(&d, 0)), vec![1, 2, 3]);    // Damage is hidden on an upgraded item
        s.level = 0;
        s.set_option(&d, 0, 7);
        s.level = 9;
        s.gem = 2;
        s.normalize(&d);
        assert_eq!((s.level, s.gem), (0, 0));                      // level and gem are held at 0 while Damage is on
    }
    #[test]
    fn glow_needs_level_17_and_a_non_cloak_but_a_costume_may_glow_at_any_level() {
        let d = data();
        let sword_item = d.item(1000).unwrap();
        assert!(sword_item.glow_blocked(16).is_some());
        assert!(sword_item.glow_blocked(17).is_none());
        assert!(d.item(1002).unwrap().glow_blocked(24).is_some());   // cloak
        assert!(d.item(1003).unwrap().glow_blocked(0).is_none());    // costume
        let mut s = sword(&d);
        s.level = 17;
        s.glow = 39;
        s.normalize(&d);
        assert_eq!(s.glow, 39);
        s.level = 16;
        s.normalize(&d);
        assert_eq!(s.glow, 0);                                      // dropping below +17 clears the glow
    }
    #[test]
    fn ranges_follow_the_item() {
        let d = data();
        let mut s = sword(&d);
        (s.count, s.level, s.gem, s.refine) = (9, 99, 9, 9);
        s.normalize(&d);
        assert_eq!((s.count, s.level, s.gem, s.refine), (1, 24, 5, 5));   // not stackable; refine max 5
        let mut p = GrantState::default();
        p.set_item(1001);
        p.count = 200;
        p.level = 3;
        p.normalize(&d);
        assert_eq!((p.count, p.level), (50, 0));                    // stack 50; cannot be upgraded
        let mut plain = GrantState::default();
        plain.set_item(1004);
        plain.count = 5;
        plain.normalize(&d);
        assert_eq!(plain.count, 1);                                 // an item without editor data is a single plain item
    }
    #[test]
    fn changing_the_item_resets_what_depended_on_it_but_keeps_recipient_and_mail() {
        let d = data();
        let mut s = sword(&d);
        s.group = 2;
        s.message = "hi".into();
        s.level = 24;
        s.set_option(&d, 0, 1);
        s.set_item(1001);
        assert_eq!((s.level, s.magic[0], s.count), (0, 0, 1));
        assert_eq!((s.group, s.target.as_str(), s.message.as_str(), s.title.as_str()), (2, "Bob", "hi", DEFAULT_TITLE));
    }
    #[test]
    fn validate_accepts_the_legal_case_and_rejects_each_illegal_one() {
        let d = data();
        let legal = || {
            let mut s = sword(&d);
            s.level = 24;
            s.glow = 10;
            s.gem = 3;
            s.refine = 5;
            s.set_option(&d, 0, 1);
            s.set_option(&d, 1, 3);
            s
        };
        assert_eq!(legal().validate(&d), Ok(()));
        let bad: Vec<(&str, Box<dyn Fn(&mut GrantState)>)> = vec![
            ("no target", Box::new(|s| s.target = " ".into())),
            ("no item", Box::new(|s| s.item = None)),
            ("count", Box::new(|s| s.count = 2)),
            ("level", Box::new(|s| s.level = 25)),
            ("gem", Box::new(|s| s.gem = 6)),
            ("refine", Box::new(|s| s.refine = 6)),
            ("glow below 17", Box::new(|s| { s.level = 16; })),
            ("glow range", Box::new(|s| s.glow = 40)),
            ("strength 0", Box::new(|s| s.value[0] = 0)),
            ("strength too high", Box::new(|s| s.value[1] = 101)),
            ("duplicate", Box::new(|s| { s.magic[1] = 1; s.value[1] = 5; })),
            ("same group", Box::new(|s| { s.magic[1] = 2; s.value[1] = 5; })),
            ("wrong kind", Box::new(|s| { s.magic[2] = 6; s.value[2] = 5; })),
            ("blocking option with level", Box::new(|s| { s.magic[2] = 7; s.value[2] = 5; })),
            ("strength without option", Box::new(|s| s.value[5] = 3)),
            ("long title", Box::new(|s| s.title = "t".repeat(MAX_TITLE + 1))),
            ("long text", Box::new(|s| s.message = "m".repeat(MAX_TEXT + 1))),
        ];
        for (name, change) in bad {
            let mut s = legal();
            change(&mut s);
            assert!(s.validate(&d).is_err(), "{name} must be rejected");
        }
        let mut max_text = legal();
        max_text.title = "t".repeat(MAX_TITLE);
        max_text.message = "m".repeat(MAX_TEXT);
        assert_eq!(max_text.validate(&d), Ok(()));
    }
    #[test]
    fn the_packet_matches_the_itemgrant_layout() {
        let d = data();
        let mut s = sword(&d);
        s.group = 2;
        s.level = 24;
        s.glow = 10;
        s.gem = 3;
        s.refine = 5;
        s.set_option(&d, 0, 1);
        s.value[0] = 40;
        s.set_option(&d, 1, 3);
        s.value[1] = 50;
        s.title = "GM delivery".into();
        s.message = "Enjoy".into();
        assert_eq!(s.validate(&d), Ok(()));
        let commands = catalog::commands();
        let c = commands.iter().find(|c| c.key == "itemgrant").unwrap();
        let body = c.packet(&s.values(), 0).unwrap().body;
        let text = |t: &str| [(t.len() as i32).to_le_bytes().to_vec(), t.as_bytes().to_vec()].concat();
        let expected = [
            vec![2],                                  // group
            text("Bob"),
            1000u16.to_le_bytes().to_vec(),
            vec![1, 24, 10, 3, 5],                     // count level glow gem refine
            vec![1, 3, 0, 0, 0, 0],                    // magic ids
            [40u16, 50, 0, 0, 0, 0].iter().flat_map(|v| v.to_le_bytes()).collect(),
            text("GM delivery"),
            text("Enjoy"),
        ]
        .concat();
        assert_eq!(body, expected);
    }
    #[test]
    fn multibyte_text_is_counted_in_characters_and_never_panics() {
        let d = data();
        let mut s = sword(&d);
        s.title = format!("a{}", "é".repeat(124));                  // 125 characters, 249 bytes
        s.normalize(&d);                                           // used to truncate by bytes and panic mid-character
        assert_eq!(s.title.chars().count(), 125);
        assert_eq!(s.validate(&d), Ok(()));
        s.title = "é".repeat(MAX_TITLE + 1);
        assert!(s.validate(&d).is_err());
    }
    #[test]
    fn text_outside_latin1_is_rejected_by_both_validators() {
        let d = data();
        for set in [|s: &mut GrantState| s.title = "hi \u{1F600}".into(), |s: &mut GrantState| s.message = "\u{0416}".into(), |s: &mut GrantState| s.target = "\u{4E2D}".into()] {
            let mut s = sword(&d);
            set(&mut s);
            assert!(s.validate(&d).unwrap_err().contains("Latin-1"));
            s.item = Some(1000);
            assert!(s.validate_basic().unwrap_err().contains("Latin-1"));
        }
        let mut ok = sword(&d);
        ok.title = "caf\u{E9}".into();
        assert_eq!(ok.validate(&d), Ok(()));
    }
    #[test]
    fn the_fallback_lets_the_server_decide_about_glow() {
        let mut s = GrantState { target: "Bob".into(), item: Some(1003), glow: 3, ..Default::default() };
        assert_eq!(s.validate_basic(), Ok(()));                    // a costume may glow below +17
        s.glow = 40;
        assert!(s.validate_basic().is_err());
    }
    #[test]
    fn options_without_a_maximum_are_not_offered() {
        let items = r#"[{"id":1,"name":"S","type":1,"kind":1,"ed":{"kind":1,"stack":1,"refine":0,"grade":1,"magic":1,"rare":0}}]"#;
        let magic = r#"[{"id":1,"name":"Zero","max":0,"maxValue":50,"kinds":[1],"excl":0,"rare":0,"magic":1,"optionKind":0},{"id":2,"name":"Ok","max":5,"maxValue":50,"kinds":[1],"excl":0,"rare":0,"magic":1,"optionKind":0}]"#;
        let d = Data::parse(items, magic).unwrap();
        let mut s = GrantState::default();
        s.set_item(1);
        assert_eq!(ids(s.legal_options(&d, 0)), vec![2]);
    }
    #[test]
    fn several_worlds_answers_are_summarised_without_hiding_a_success() {
        assert_eq!(results_text(&[]), None);
        assert!(results_text(&[1, 0, 1]).unwrap().starts_with("Sent"));
        let none = results_text(&[1, 1, 1]).unwrap();
        assert!(none.contains("not online") && none.contains("x3 Worlds"));
        assert!(results_text(&[1, 4]).unwrap().contains("mail"));
    }
    #[test]
    fn results_read_as_words() {
        assert!(result_text(0).starts_with("Sent"));
        assert_eq!(result_text(1), "Character not online.");
        assert!(result_text(4).contains("mail"));
    }
    #[test]
    fn the_extracted_catalog_loads_when_it_is_present() {
        let dir = Path::new(env!("CARGO_MANIFEST_DIR")).join("../../WEB/public");
        let Ok(d) = Data::load(&dir) else { return }; // `pnpm extract` output is not committed
        let sword = d.item(101).expect("item 101");
        assert!(sword.grade && sword.magic && sword.max_count() == 1 && sword.refine > 0);
        assert!(!d.magic.is_empty() && d.magic.iter().all(|m| m.max > 0 && !m.name.is_empty()));
        assert!(d.filter(&Filters { text: "sword".into(), ..Default::default() }).len() > 1);
    }

    fn rods() -> Data {
        // 1312 has fMRevision 1.0, 1355 has 0.0 (live data); option 86 has wMaxValue 48, bRvType 2 (magic revision), max stored 213.
        let items = r#"[
          {"id":1312,"name":"Sepira Rod","type":1,"kind":9,"ed":{"kind":9,"stack":1,"refine":5,"grade":1,"magic":1,"rare":1,"rev":[0,1,0,0]}},
          {"id":1355,"name":"Radiant Rod","type":1,"kind":9,"ed":{"kind":9,"stack":1,"refine":5,"grade":1,"magic":1,"rare":1}}
        ]"#;
        let magic = r#"[
          {"id":86,"name":"Magic Hit Chance","max":213,"maxValue":48,"rvType":2,"kinds":[9],"excl":0,"rare":1,"magic":1,"optionKind":0},
          {"id":11,"name":"Attack Rate","max":128,"maxValue":50,"rvType":0,"kinds":[9],"excl":0,"rare":1,"magic":1,"optionKind":0}
        ]"#;
        Data::parse(items, magic).unwrap()
    }
    #[test]
    fn the_in_game_value_uses_the_servers_formula_and_the_items_revision() {
        let d = rods();
        let m = d.magic(86).unwrap();
        assert_eq!(game_value(d.item(1312).unwrap(), m, 213), 102);   // 213 * 48 / 100
        assert_eq!(game_value(d.item(1355).unwrap(), m, 213), 1);     // revision 0: always shows 1
        assert_eq!(game_value(d.item(1355).unwrap(), d.magic(11).unwrap(), 128), 64); // bRvType 0 = revision 1.0
        assert_eq!(game_value(d.item(1312).unwrap(), m, 1), 1);       // never below 1
        assert_eq!(stored_for_game(d.item(1312).unwrap(), m, 102), 213);
        assert!(has_effect(d.item(1312).unwrap(), m) && !has_effect(d.item(1355).unwrap(), m));
    }
    #[test]
    fn options_with_no_effect_on_the_item_are_listed_after_the_useful_ones() {
        let d = rods();
        let mut s = GrantState::default();
        s.set_item(1355);
        assert_eq!(ids(s.legal_options(&d, 0)), vec![11, 86]);         // 86 has no effect on 1355: last
        s.set_item(1312);
        assert_eq!(ids(s.legal_options(&d, 0)), vec![86, 11]);         // both useful: chart order
        s.set_option(&d, 0, 86);
        assert!(s.summary(&d).contains("Magic Hit Chance 102"));       // the summary says what the player will see
    }
    #[test]
    fn the_real_rods_show_what_the_player_saw(){
        let dir = Path::new(env!("CARGO_MANIFEST_DIR")).join("../../WEB/public");
        let Ok(d) = Data::load(&dir) else { return };
        let (Some(a), Some(b), Some(m)) = (d.item(1312), d.item(1355), d.magic(86)) else { return };
        assert_eq!((game_value(a, m, 213), game_value(b, m, 213)), (102, 1));
    }
    fn named_dir(meta: &str) -> PathBuf {
        let dir = std::env::temp_dir().join(format!("happy-grant-test-{}-{}", std::process::id(), meta.len()));
        std::fs::create_dir_all(&dir).unwrap();
        let items = r#"[
          {"id":1,"name":"Iron Sword","type":1,"kind":1,"det":{"desc":"Type : Weapons\nType : One-Handed Sword"}},
          {"id":2,"name":"Old Sword","type":1,"kind":1,"det":{"desc":"Type : Weapons\nType : One-Handed Sword"}},
          {"id":3,"name":"Rare Sword","type":1,"kind":1,"det":{"desc":"Type : Weapons\nType : Sword"}},
          {"id":4,"name":"Oak Bow","type":4,"kind":6,"det":{"desc":"Type : Weapons\nType : Bow"}},
          {"id":5,"name":"Mystery","type":41,"kind":0,"det":{"desc":"Type : Stuff\nType : Thing"}},
          {"id":6,"name":"Mystery 2","type":41,"kind":0,"det":{"desc":"Type : Stuff"}},
          {"id":7,"name":"Odd","type":19,"kind":0,"det":{"desc":"Type : Bits"}},
          {"id":8,"name":"Odd 2","type":19,"kind":0,"det":{"desc":"Type : Other things"}},
          {"id":9,"name":"Silent","type":20,"kind":99}
        ]"#;
        std::fs::write(dir.join("items.json"), items).unwrap();
        std::fs::write(dir.join("magic.json"), "[]").unwrap();
        std::fs::write(dir.join("meta.json"), meta).unwrap();
        dir
    }
    #[test]
    fn categories_and_kinds_get_readable_names_when_loaded_from_a_folder() {
        let dir = named_dir(r#"{"types":{"1":"Weapon","4":"Long-range Weapon"}}"#);
        let d = Data::load(&dir).unwrap();
        std::fs::remove_dir_all(&dir).ok();
        // meta names win; type 41 has one consistent client label ("Stuff"); 19 disagrees and 20 has none: "Other", last.
        assert_eq!(d.categories, vec![(1, "Weapon".into()), (4, "Long-range Weapon".into()), (41, "Stuff".into()), (19, "Other (type 19)".into()), (20, "Other (type 20)".into())]);
        // the most common label wins (2 of 3), kind 0 is "No kind", an unlabelled unknown kind is "Kind N"
        assert_eq!(d.kind_name(1), "One-Handed Sword");
        assert_eq!((d.kind_name(6).as_str(), d.kind_name(0).as_str(), d.kind_name(99).as_str()), ("Bow", "No kind", "Kind 99"));
        let ids = |k: &[(u8, String)]| k.iter().map(|x| x.0).collect::<Vec<_>>();
        assert_eq!(ids(d.kinds_for(None)), vec![0, 1, 6, 99]);
        assert_eq!(ids(d.kinds_for(Some(1))), vec![1]);
        assert_eq!(ids(d.kinds_for(Some(4))), vec![6]);
        let f = |f: Filters| d.filter(&f).iter().map(|&n| d.items[n].id).collect::<Vec<_>>();
        assert_eq!(f(Filters { category: Some(1), kind: Some(1), ..Default::default() }), vec![1, 2, 3]);
        assert_eq!(f(Filters { kind: Some(6), ..Default::default() }), vec![4]);
        assert_eq!(f(Filters { category: Some(4), kind: Some(1), ..Default::default() }), Vec::<u16>::new());
    }
    #[test]
    fn duplicate_kind_labels_get_their_number() {
        let items = r#"[{"id":1,"name":"A","type":12,"kind":111,"det":{"desc":"Type : X\nType : Companion Skill"}},
                         {"id":2,"name":"B","type":12,"kind":112,"det":{"desc":"Type : X\nType : Companion Skill"}}]"#;
        let d = Data::parse(items, "[]").unwrap();
        assert_eq!((d.kind_name(111).as_str(), d.kind_name(112).as_str()), ("Companion Skill (kind 111)", "Companion Skill (kind 112)"));
    }
    #[test]
    fn a_stale_extract_without_maxvalue_is_refused() {
        let e = Data::parse("[]", r#"[{"id":1,"name":"A","max":5,"kinds":[1]}]"#).err().unwrap();
        assert!(e.contains("pnpm extract"));
    }
    #[test]
    fn glow_names_come_from_the_client_enum() {
        assert_eq!((glow_label(0).as_str(), glow_label(1).as_str(), glow_label(17).as_str()), ("None", "Sea", "QT pink"));
        assert_eq!(glow_label(15), "Gold");
        assert_eq!(glow_label(20), "Effect E3");
        assert_eq!(glow_label(39), "Effect E22");
        assert!(glow_label(19).contains("unreliable") && glow_label(30).contains("unreliable"));
        assert!(glow_label(18).contains("looks like E3") && glow_label(25).contains("looks like E9"));
    }
    #[test]
    fn the_item_filters_combine() {
        let items = r#"[
          {"id":1,"name":"Iron Sword","type":1,"kind":1,"det":{"level":10,"cls":1},"ed":{"kind":1,"stack":1,"refine":5,"grade":1,"magic":1,"rare":0}},
          {"id":2,"name":"Oak Staff","type":1,"kind":9,"det":{"level":40,"cls":8},"ed":{"kind":9,"stack":1,"refine":0,"grade":0,"magic":1,"rare":0}},
          {"id":3,"name":"Potion","type":7,"kind":7,"det":{"level":1},"ed":{"kind":7,"stack":50,"refine":0,"grade":0,"magic":0,"rare":0}}
        ]"#;
        let d = Data::parse(items, "[]").unwrap();
        let f = |f: Filters| d.filter(&f).iter().map(|&n| d.items[n].id).collect::<Vec<_>>();
        assert_eq!(f(Filters::default()), vec![1, 2, 3]);
        assert_eq!(f(Filters { text: "staff".into(), ..Default::default() }), vec![2]);
        assert_eq!(f(Filters { text: "3".into(), ..Default::default() }), vec![3]);
        assert_eq!(f(Filters { category: Some(1), ..Default::default() }), vec![1, 2]);
        assert_eq!(f(Filters { class: Some(3), ..Default::default() }), vec![2, 3]);   // Magician; the unrestricted potion fits all
        assert_eq!(f(Filters { min_level: 5, max_level: 20, ..Default::default() }), vec![1]);
        assert_eq!(f(Filters { grade: true, ..Default::default() }), vec![1]);
        assert_eq!(f(Filters { magic: true, ..Default::default() }), vec![1, 2]);
        assert_eq!(f(Filters { stack: true, ..Default::default() }), vec![3]);
        assert_eq!(d.categories.iter().map(|c| c.0).collect::<Vec<_>>(), vec![1, 7]);
    }
}

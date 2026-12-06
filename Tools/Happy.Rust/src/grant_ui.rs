//! The "Grant item" screen and the gift catalog list. All rules live in `happy::grant`; this file only draws them.
use eframe::egui::{self, Color32, RichText, TextureHandle, Ui};
use happy::grant::{self, Data, Filters, GrantState, ItemInfo, MAGIC_SLOTS};
use serde_json::Value;
use std::{collections::{BTreeMap, HashMap}, path::{Path, PathBuf}};

const ACCENT: Color32 = Color32::from_rgb(94, 221, 199);
const DIM: Color32 = Color32::from_rgb(151, 166, 188);
const WARN: Color32 = Color32::from_rgb(240, 180, 90);

/// Item icons (`icons/<iconBest>.png`), decoded once and kept as textures. A missing file is remembered as `None`.
#[derive(Default)]
pub struct Icons(HashMap<u32, Option<TextureHandle>>);
impl Icons {
    pub fn show(&mut self, ui: &mut Ui, data: &Data, icon: Option<u32>, size: f32) {
        let tex = icon.and_then(|n| {
            self.0
                .entry(n)
                .or_insert_with(|| load(ui.ctx(), &data.icon_path(n), n))
                .as_ref()
        });
        match tex {
            Some(t) => {
                ui.image((t.id(), egui::vec2(size, size)));
            }
            None => {
                let (rect, _) = ui.allocate_exact_size(egui::vec2(size, size), egui::Sense::hover());
                ui.painter().rect_stroke(rect, 3.0, egui::Stroke::new(1.0_f32, DIM), egui::StrokeKind::Inside);
            }
        }
    }
}
fn load(ctx: &egui::Context, path: &Path, n: u32) -> Option<TextureHandle> {
    let img = image::open(path).ok()?.to_rgba8();
    let size = [img.width() as usize, img.height() as usize];
    Some(ctx.load_texture(format!("icon{n}"), egui::ColorImage::from_rgba_unmultiplied(size, img.as_raw()), egui::TextureOptions::LINEAR))
}

pub struct GrantScreen {
    pub state: GrantState,
    pub web_dir: String,
    pub data: Result<Data, String>,
    pub icons: Icons,
    filters: Filters,
    hits: Vec<usize>,
    hits_for: Option<Filters>,
    option_filter: [String; MAGIC_SLOTS],
}
impl GrantScreen {
    pub fn new() -> Self {
        let dir = grant::default_web_dir();
        let mut screen = Self {
            state: GrantState::default(),
            web_dir: dir.to_string_lossy().into_owned(),
            data: Err(String::new()),
            icons: Icons::default(),
            filters: Filters::default(),
            hits: vec![],
            hits_for: None,
            option_filter: Default::default(),
        };
        screen.reload();
        screen
    }
    pub fn reload(&mut self) {
        self.data = Data::load(&PathBuf::from(self.web_dir.trim()));
        self.hits_for = None;
        self.icons = Icons::default();
    }
    pub fn data(&self) -> Option<&Data> {
        self.data.as_ref().ok()
    }
}

fn hint(ui: &mut Ui, text: &str) {
    ui.label(RichText::new(text).small().color(DIM));
}
fn section(ui: &mut Ui, title: &str, body: impl FnOnce(&mut Ui)) {
    ui.add_space(6.0);
    egui::Frame::group(ui.style()).show(ui, |ui| {
        ui.set_width(ui.available_width());
        ui.label(RichText::new(title).strong().color(ACCENT));
        body(ui);
    });
}
fn pick(ui: &mut Ui, id: &str, selected: &mut u8, max: u8, label: impl Fn(u8) -> String) {
    egui::ComboBox::from_id_salt(id)
        .selected_text(label(*selected))
        .show_ui(ui, |ui| {
            for n in 0..=max {
                ui.selectable_value(selected, n, label(n));
            }
        });
}

/// What the screen asks Happy to do.
pub enum Action {
    /// Review and send these `itemgrant` values; the string is the one-line summary shown in the review.
    Send(Value, String),
    Reload,
}

impl GrantScreen {
    pub fn show(&mut self, ui: &mut Ui, groups: &BTreeMap<u8, String>, can_send: bool, results: &[u8]) -> Option<Action> {
        let mut action = None;
        ui.heading("Grant item");
        ui.label(RichText::new("Build one item and mail it to a character who is online. The Map server checks every value again and every attempt is logged.").color(DIM));
        self.catalog_bar(ui, &mut action);
        egui::ScrollArea::vertical().id_salt("grant").auto_shrink([false, false]).show(ui, |ui| {
            self.recipient(ui, groups);
            self.item_section(ui);
            self.enhancement(ui);
            self.options(ui);
            self.mail(ui);
            self.footer(ui, can_send, results, &mut action);
        });
        action
    }
    fn catalog_bar(&mut self, ui: &mut Ui, action: &mut Option<Action>) {
        ui.horizontal(|ui| {
            ui.label(RichText::new("Item data (WEB/public)").small().color(DIM));
            ui.add(egui::TextEdit::singleline(&mut self.web_dir).desired_width(380.0));
            if ui.button("Load").clicked() {
                *action = Some(Action::Reload);
            }
            match &self.data {
                Ok(d) => ui.label(RichText::new(format!("{} items, {} options", d.items.len(), d.magic.len())).small().color(ACCENT)),
                Err(_) => ui.label(RichText::new("not loaded").small().color(WARN)),
            };
        });
        if let Err(e) = &self.data {
            ui.colored_label(WARN, "Item data not found, so there are no pictures or lists: enter the numbers by hand. The server still checks everything.");
            hint(ui, &format!("Run `pnpm extract` in WEB (needs the game files and the database), or point the folder above at a WEB/public that has items.json, magic.json and icons/. {e}"));
        }
    }
    fn recipient(&mut self, ui: &mut Ui, groups: &BTreeMap<u8, String>) {
        section(ui, "1 · Recipient", |ui| {
            ui.horizontal(|ui| {
                ui.label("World");
                let name = |g: u8| match (g, groups.get(&g)) {
                    (0, _) => "All Worlds".to_owned(),
                    (_, Some(n)) => format!("{n} (group {g})"),
                    (_, None) => format!("Group {g}"),
                };
                egui::ComboBox::from_id_salt("grant-group").selected_text(name(self.state.group)).show_ui(ui, |ui| {
                    let mut ids: Vec<u8> = std::iter::once(0).chain(groups.keys().copied()).collect();
                    if groups.is_empty() {
                        ids.push(1);
                    }
                    for g in ids {
                        ui.selectable_value(&mut self.state.group, g, name(g));
                    }
                });
            });
            hint(ui, "Which World server to ask. \"All Worlds\" asks every connected World, so each one that does not have the character also answers \"not online\".");
            ui.horizontal(|ui| {
                ui.label("Character");
                ui.add(egui::TextEdit::singleline(&mut self.state.target).desired_width(220.0).hint_text("character name"));
            });
            hint(ui, "The character must be online right now. Offline characters are not supported yet; the server answers \"not online\".");
        });
    }
    fn item_section(&mut self, ui: &mut Ui) {
        section(ui, "2 · Item", |ui| {
            let Ok(data) = &self.data else {
                ui.horizontal(|ui| {
                    ui.label("Item id");
                    let mut id = self.state.item.unwrap_or(0);
                    ui.add(egui::DragValue::new(&mut id).range(0..=u16::MAX));
                    if Some(id) != self.state.item && id != 0 {
                        self.state.set_item(id);
                    }
                });
                hint(ui, "The item's number from TITEMCHART. Without the item data the editor cannot check what the item allows.");
                return;
            };
            filter_bar(ui, data, &mut self.filters);
            if self.hits_for.as_ref() != Some(&self.filters) {
                self.hits = data.filter(&self.filters);
                self.hits_for = Some(self.filters.clone());
            }
            ui.label(RichText::new(format!("{} matching items. Click a picture to choose it.", self.hits.len())).small().color(DIM));
            let mut chosen = None;
            let (tile_w, tile_h) = (84.0, 92.0); // one height for the row and the tile (show_rows needs the real row height incl. spacing)
            let cols = ((ui.available_width() - 16.0) / tile_w).floor().max(1.0) as usize;
            let rows = self.hits.len().div_ceil(cols);
            egui::ScrollArea::vertical().id_salt("grant-items").max_height(300.0).auto_shrink([false, true]).show_rows(ui, tile_h, rows, |ui, range| {
                ui.spacing_mut().item_spacing.y = 0.0; // a row is exactly tile_h tall, as show_rows assumes
                for row in range {
                    ui.horizontal(|ui| {
                        ui.spacing_mut().item_spacing.x = 0.0;
                        for n in row * cols..((row + 1) * cols).min(self.hits.len()) {
                            let item = &data.items[self.hits[n]];
                            if tile(ui, data, &mut self.icons, item, self.state.item == Some(item.id), tile_w, tile_h) {
                                chosen = Some(item.id);
                            }
                        }
                    });
                }
            });
            if let Some(id) = chosen {
                self.state.set_item(id);
            }
            match self.state.item.and_then(|id| data.item(id)) {
                Some(item) => item_card(ui, data, &mut self.icons, item),
                None => hint(ui, "No item chosen yet."),
            }
        });
    }
    fn enhancement(&mut self, ui: &mut Ui) {
        section(ui, "3 · Enhancement", |ui| {
            let item = self.data().and_then(|d| self.state.item.and_then(|id| d.item(id))).cloned();
            let s = &mut self.state;
            let blocked = self.data.as_ref().map(|d| s.option_blocks_upgrade(d)).unwrap_or(false);
            let Some(item) = item else {
                // No item data: plain numbers with the server's ranges.
                ui.horizontal_wrapped(|ui| {
                    ui.label("Count");
                    ui.add(egui::DragValue::new(&mut s.count).range(1..=255));
                    ui.label("Upgrade");
                    ui.add(egui::DragValue::new(&mut s.level).range(0..=grant::ITEM_LEVEL_MAX));
                    ui.label("Glow");
                    ui.add(egui::DragValue::new(&mut s.glow).range(0..=grant::GLOW_MAX));
                    ui.label("Gem");
                    ui.add(egui::DragValue::new(&mut s.gem).range(0..=grant::GEM_MAX));
                    ui.label("Refine");
                    ui.add(egui::DragValue::new(&mut s.refine).range(0..=255));
                });
                hint(ui, "Count 1+, upgrade 0-24, glow 0-39 (needs upgrade 17+), gem 0-5, refine up to the item's maximum.");
                return;
            };
            ui.horizontal(|ui| {
                ui.label("Count");
                if item.max_count() > 1 {
                    ui.add(egui::Slider::new(&mut s.count, 1..=item.max_count()));
                } else {
                    ui.label("1");
                }
            });
            hint(ui, &if item.max_count() > 1 { format!("How many in the stack (1 to {}).", item.max_count()) } else { "This item does not stack, so it is always 1.".into() });

            let upgrade_reason = if !item.grade { Some("This item cannot be upgraded.") } else if blocked { Some("Not with an attack/armour option (Damage, Armour, ...): remove it first.") } else { None };
            ui.horizontal(|ui| {
                ui.label("Upgrade level");
                ui.add_enabled_ui(upgrade_reason.is_none(), |ui| pick(ui, "grant-level", &mut s.level, grant::ITEM_LEVEL_MAX, |n| if n == 0 { "+0 (none)".into() } else { format!("+{n}") }));
            });
            hint(ui, upgrade_reason.unwrap_or("The \"+N\" enhancement shown on the item, +0 to +24."));

            let glow_reason = item.glow_blocked(s.level);
            ui.horizontal(|ui| {
                ui.label("Glow");
                ui.add_enabled_ui(glow_reason.is_none(), |ui| pick(ui, "grant-glow", &mut s.glow, grant::GLOW_MAX, grant::glow_label));
            });
            hint(ui, glow_reason.unwrap_or("A coloured glow around the item (names from the game; the E-numbered ones have no game name). Cosmetic only; needs upgrade +17."));

            ui.horizontal(|ui| {
                ui.label("Gem");
                ui.add_enabled_ui(upgrade_reason.is_none(), |ui| pick(ui, "grant-gem", &mut s.gem, grant::GEM_MAX, |n| if n == 0 { "No gem".into() } else { format!("Gem {n}") }));
            });
            hint(ui, upgrade_reason.unwrap_or("The gem tier set into the item, 0 to 5. Follows the same rules as the upgrade level."));

            ui.horizontal(|ui| {
                ui.label("Refine");
                ui.add_enabled_ui(item.refine > 0, |ui| pick(ui, "grant-refine", &mut s.refine, item.refine, |n| n.to_string()));
            });
            hint(ui, &if item.refine > 0 { format!("How many refinements the item already has, 0 to {} (its maximum).", item.refine) } else { "This item cannot be refined.".into() });
        });
    }
    fn options(&mut self, ui: &mut Ui) {
        section(ui, "4 · Magic options", |ui| {
            hint(ui, "Extra bonuses listed on the item (for example Strength or Critical Hit). Choose up to six. \"Strength\" is how big the bonus is, from 1 up to that option's maximum.");
            let Ok(data) = &self.data else {
                for slot in 0..MAGIC_SLOTS {
                    ui.horizontal(|ui| {
                        ui.label(format!("Option {}", slot + 1));
                        ui.add(egui::DragValue::new(&mut self.state.magic[slot]).range(0..=255).prefix("id "));
                        ui.add(egui::DragValue::new(&mut self.state.value[slot]).range(0..=u16::MAX).prefix("strength "));
                    });
                }
                hint(ui, "Option id 0 = empty. The ids and their maximum strengths are in TITEMMAGICCHART.");
                return;
            };
            let Some(item) = self.state.item.and_then(|id| data.item(id)) else {
                hint(ui, "Choose an item first.");
                return;
            };
            if !item.magic {
                ui.colored_label(WARN, "This item cannot take magic options.");
                return;
            }
            for slot in 0..MAGIC_SLOTS {
                let legal: Vec<(u8, String)> = self.state.legal_options(data, slot).iter().map(|m| (m.id, option_label(item, m))).collect();
                let current = data.magic(self.state.magic[slot]);
                let mut picked = None;
                ui.horizontal(|ui| {
                    ui.label(format!("Option {}", slot + 1));
                    let text = current.map(|m| option_label(item, m)).unwrap_or_else(|| "— none —".into());
                    egui::ComboBox::from_id_salt(("grant-option", slot)).width(220.0).selected_text(text).show_ui(ui, |ui| {
                        ui.add(egui::TextEdit::singleline(&mut self.option_filter[slot]).hint_text("search"));
                        let f = self.option_filter[slot].to_lowercase();
                        if ui.selectable_label(current.is_none(), "— none —").clicked() {
                            picked = Some(0);
                            ui.close();
                        }
                        for (id, name) in &legal {
                            if f.is_empty() || name.to_lowercase().contains(&f) {
                                if ui.selectable_label(self.state.magic[slot] == *id, name).clicked() {
                                    picked = Some(*id);
                                    ui.close();
                                }
                            }
                        }
                    });
                    if let Some(m) = current {
                        ui.label("Strength");
                        ui.add(
                            egui::Slider::new(&mut self.state.value[slot], 1..=m.max.max(1))
                                .custom_formatter(|v, _| format!("{} in game", grant::game_value(item, m, v as u16)))
                                .custom_parser(|text| text.trim().parse::<u16>().ok().map(|g| grant::stored_for_game(item, m, g) as f64)),
                        );
                        if ui.button("Clear").clicked() {
                            picked = Some(0);
                        }
                    }
                });
                if let Some(m) = current {
                    let value = self.state.value[slot];
                    hint(ui, &format!(
                        "How strong the bonus is. The slider shows the number the player will see (here {}, up to {}); the server stores {} of {}. {}{}",
                        grant::game_value(item, m, value), grant::game_value(item, m, m.max), value, m.max,
                        if grant::has_effect(item, m) { "" } else { "This option has no effect on this item: it always shows 1. " },
                        if m.option_kind { "Attack/armour options cannot be combined with an upgrade level or gem." } else { "" }));
                }
                if let Some(id) = picked {
                    self.state.set_option(data, slot, id);
                }
            }
            hint(ui, "Options already used, and options of the same family as one you chose, are hidden from the other rows.");
        });
    }
    fn mail(&mut self, ui: &mut Ui) {
        section(ui, "5 · Mail", |ui| {
            ui.horizontal(|ui| {
                ui.label("Title");
                ui.add(egui::TextEdit::singleline(&mut self.state.title).char_limit(grant::MAX_TITLE).desired_width(320.0));
                ui.label(RichText::new(format!("{}/{}", self.state.title.chars().count(), grant::MAX_TITLE)).small().color(DIM));
            });
            ui.label("Message");
            ui.add(egui::TextEdit::multiline(&mut self.state.message).char_limit(grant::MAX_TEXT).desired_rows(3).desired_width(f32::INFINITY));
            hint(ui, &format!("{}/{} characters. The letter arrives from \"operator\" as a package with the item attached. Plain Latin-1 text only.", self.state.message.chars().count(), grant::MAX_TEXT));
        });
    }
    fn footer(&mut self, ui: &mut Ui, can_send: bool, results: &[u8], action: &mut Option<Action>) {
        ui.add_space(8.0);
        match self.data.as_ref() {
            Ok(d) => self.state.normalize(d),
            Err(_) => {}
        }
        let check = match &self.data {
            Ok(d) => self.state.validate(d),
            Err(_) => self.state.validate_basic(),
        };
        match &check {
            Ok(()) => {
                let line = self.data().map(|d| self.state.summary(d)).unwrap_or_else(|| format!("item #{} to {}", self.state.item.unwrap_or(0), self.state.target.trim()));
                ui.label(RichText::new(format!("Will send: {line}")).strong());
            }
            Err(e) => {
                ui.colored_label(WARN, e);
            }
        }
        ui.horizontal(|ui| {
            if ui.add_enabled(check.is_ok() && can_send, egui::Button::new("Review and send")).clicked() {
                let summary = self.data().map(|d| self.state.summary(d)).unwrap_or_default();
                *action = Some(Action::Send(self.state.values(), summary));
            }
            if !can_send {
                hint(ui, "Connect with an authority-1 operator to send.");
            }
        });
        if let Some(text) = grant::results_text(results) {
            ui.colored_label(if results.contains(&0) { ACCENT } else { WARN }, format!("Result: {text}"));
        }
    }
}

/// "Name (up to N)" with N the in-game maximum; an option that cannot show anything on this item says so.
fn option_label(item: &ItemInfo, m: &grant::MagicInfo) -> String {
    if grant::has_effect(item, m) {
        format!("{}{} (up to {})", m.name, m.tag(), grant::game_value(item, m, m.max))
    } else {
        format!("{} — no effect on this item (shows 1)", m.name)
    }
}
fn filter_bar(ui: &mut Ui, data: &Data, f: &mut Filters) {
    ui.horizontal_wrapped(|ui| {
        ui.label("Search");
        ui.add(egui::TextEdit::singleline(&mut f.text).desired_width(180.0).hint_text("name or id"));
        ui.label("Category");
        let cat = |c: Option<u8>| c.map(|t| data.categories.iter().find(|x| x.0 == t).map(|x| x.1.clone()).unwrap_or_default()).unwrap_or_else(|| "Any".into());
        egui::ComboBox::from_id_salt("grant-cat").selected_text(cat(f.category)).show_ui(ui, |ui| {
            ui.selectable_value(&mut f.category, None, "Any");
            for (t, name) in &data.categories {
                ui.selectable_value(&mut f.category, Some(*t), name);
            }
        });
        // The kinds offered depend on the category; a kind that no longer fits is dropped.
        if f.kind.is_some_and(|k| !data.kinds_for(f.category).iter().any(|x| x.0 == k)) {
            f.kind = None;
        }
        ui.label("Kind");
        egui::ComboBox::from_id_salt("grant-kind").selected_text(f.kind.map(|k| data.kind_name(k)).unwrap_or_else(|| "Any".into())).show_ui(ui, |ui| {
            ui.selectable_value(&mut f.kind, None, "Any");
            for (k, name) in data.kinds_for(f.category) {
                ui.selectable_value(&mut f.kind, Some(*k), name);
            }
        });
        ui.label("Class");
        egui::ComboBox::from_id_salt("grant-class").selected_text(f.class.map(|c| grant::CLASS_NAMES[c as usize]).unwrap_or("Any")).show_ui(ui, |ui| {
            ui.selectable_value(&mut f.class, None, "Any");
            for (c, name) in grant::CLASS_NAMES.iter().enumerate() {
                ui.selectable_value(&mut f.class, Some(c as u8), *name);
            }
        });
    });
    ui.horizontal_wrapped(|ui| {
        ui.label("Item level");
        ui.add(egui::DragValue::new(&mut f.min_level).range(0..=255).prefix("from "));
        ui.add(egui::DragValue::new(&mut f.max_level).range(0..=255).prefix("to "));
        ui.checkbox(&mut f.grade, "can be upgraded");
        ui.checkbox(&mut f.magic, "takes magic options");
        ui.checkbox(&mut f.stack, "stackable");
        if ui.button("Clear filters").clicked() {
            *f = Filters::default();
        }
    });
    hint(ui, "Type part of a name or an exact id; the filters narrow the list further. Category is the broad group (Weapon, Armour, ...), Kind the specific sort (One-Handed Sword, Bow, ...). Level 255 means no upper limit.");
}
/// One picture tile of the grid: the icon with its name under it; the full name is in the tooltip.
fn tile(ui: &mut Ui, data: &Data, icons: &mut Icons, item: &ItemInfo, selected: bool, w: f32, h: f32) -> bool {
    let (rect, resp) = ui.allocate_exact_size(egui::vec2(w, h), egui::Sense::click());
    if selected || resp.hovered() {
        ui.painter().rect_filled(rect, 4.0, if selected { Color32::from_rgb(34, 91, 89) } else { Color32::from_rgb(36, 48, 66) });
    }
    let mut child = ui.new_child(egui::UiBuilder::new().max_rect(rect.shrink(3.0)).layout(egui::Layout::top_down(egui::Align::Center)));
    icons.show(&mut child, data, item.icon, 48.0);
    child.add(egui::Label::new(RichText::new(&item.name).small()).truncate());
    resp.on_hover_text(if item.level > 0 { format!("{}\n#{} · level {}", item.name, item.id, item.level) } else { format!("{}\n#{}", item.name, item.id) })
        .clicked()
}

fn item_card(ui: &mut Ui, data: &Data, icons: &mut Icons, item: &ItemInfo) {
    egui::Frame::group(ui.style()).show(ui, |ui| {
        ui.horizontal(|ui| {
            icons.show(ui, data, item.icon, 72.0);
            ui.vertical(|ui| {
                ui.label(RichText::new(&item.name).heading());
                ui.label(RichText::new(format!(
                    "#{}  ·  {}  ·  {}{}",
                    item.id,
                    data.category_name(item.ty),
                    data.kind_name(item.kind),
                    if item.level > 0 { format!("  ·  level {}", item.level) } else { String::new() }
                )).color(DIM));
                ui.horizontal_wrapped(|ui| {
                    badge(ui, item.grade, "can be upgraded");
                    badge(ui, item.magic, "takes magic options");
                    badge(ui, item.max_count() > 1, &format!("stacks to {}", item.max_count()));
                    badge(ui, item.refine > 0, &format!("refine up to {}", item.refine));
                });
            });
        });
        if !item.desc.is_empty() {
            ui.label(RichText::new(&item.desc).small().color(DIM));
        }
    });
}
fn badge(ui: &mut Ui, on: bool, text: &str) {
    let (fg, bg) = if on { (Color32::BLACK, ACCENT) } else { (DIM, Color32::from_rgb(40, 50, 66)) };
    let label = if on { text.to_owned() } else { format!("no: {text}") };
    ui.label(RichText::new(format!(" {label} ")).small().color(fg).background_color(bg));
}

/// The World's gift catalog with an icon and the item's name next to each gift that is an item.
pub fn gift_list(ui: &mut Ui, data: Option<&Data>, icons: &mut Icons, gifts: &[Value]) {
    if gifts.is_empty() {
        ui.label(RichText::new("No gift catalog received yet. Press \"Load gift catalog\".").color(DIM));
        return;
    }
    egui::ScrollArea::vertical().id_salt("gift-list").auto_shrink([false, false]).show_rows(ui, 40.0, gifts.len(), |ui, range| {
        for g in &gifts[range] {
            let n = |k: &str| g[k].as_u64().unwrap_or(0);
            let (kind, value) = (n("gift_type"), n("value"));
            let item = (kind == 1).then(|| data.and_then(|d| d.item(value as u16))).flatten();
            ui.horizontal(|ui| {
                match (data, item) {
                    (Some(d), Some(i)) => icons.show(ui, d, i.icon, 36.0),
                    _ => {
                        ui.allocate_space(egui::vec2(36.0, 36.0));
                    }
                }
                let what = match (kind, item) {
                    (1, Some(i)) => format!("{} x{}", i.name, n("count")),
                    (1, None) => format!("Item #{value} x{}", n("count")),
                    (2, _) => format!("Magic item template #{value} x{}", n("count")),
                    (3, _) => format!("{value} copper"),
                    (4, _) => format!("{value} merit"),
                    (5, _) => format!("{value} EXP"),
                    _ => format!("type {kind}, value {value}"),
                };
                ui.vertical(|ui| {
                    ui.label(RichText::new(format!("#{}  {}", n("gift_id"), what)).strong());
                    ui.label(RichText::new(g["title"].as_str().unwrap_or("")).small().color(DIM));
                });
            });
        }
    });
}

#[cfg(test)]
mod tests {
    use super::*;
    use serde_json::json;

    #[test]
    fn the_screen_renders_with_and_without_item_data() {
        let items = r#"[{"id":1000,"name":"Sword","type":1,"kind":1,"iconBest":5,"ed":{"kind":1,"stack":1,"refine":5,"grade":1,"magic":1,"rare":1}}]"#;
        let magic = r#"[{"id":1,"name":"Strength","max":133,"maxValue":50,"kinds":[1],"excl":1,"rare":1,"magic":1,"optionKind":0}]"#;
        let ctx = egui::Context::default();
        let mut screen = GrantScreen::new();
        let groups = BTreeMap::from([(1u8, "World".to_owned())]);
        for data in [Err("missing".to_owned()), Ok(Data::parse(items, magic).unwrap())] {
            screen.data = data;
            screen.state.set_item(1000);
            if let Ok(d) = &screen.data {
                screen.state.set_option(d, 0, 1);
            }
            for _ in 0..2 {
                let _ = ctx.run(Default::default(), |ctx| {
                    egui::CentralPanel::default().show(ctx, |ui| {
                        screen.show(ui, &groups, true, &[1, 0]);
                    });
                });
            }
        }
        let _ = ctx.run(Default::default(), |ctx| {
            egui::CentralPanel::default().show(ctx, |ui| {
                gift_list(ui, screen.data.as_ref().ok(), &mut screen.icons, &[json!({"gift_id":1,"gift_type":1,"value":1000,"count":1,"title":"t"})])
            });
        });
    }
}

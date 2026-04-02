use std::collections::HashSet;
use std::fs;
use std::path::{Path, PathBuf};

use serde::Deserialize;

use crate::scoring::Fingerprint;
use crate::RecognizerError;

#[derive(Debug, Clone)]
pub struct ReferenceCard {
    pub oracle_card_id: String,
    pub name: String,
    pub image_path: PathBuf,
    pub fingerprint: Fingerprint,
}

#[derive(Debug, Clone)]
pub struct ReferenceCorpus {
    cards: Vec<ReferenceCard>,
    expected_aspect_ratio: f32,
}

impl ReferenceCorpus {
    pub fn load(manifest_path: impl AsRef<Path>) -> Result<Self, RecognizerError> {
        let manifest_path = manifest_path.as_ref();
        let manifest_dir = manifest_path.parent().unwrap_or_else(|| Path::new("."));
        let manifest_contents = fs::read_to_string(manifest_path)?;
        let manifest: ReferenceManifest =
            serde_json::from_str(&manifest_contents).map_err(|err| {
                RecognizerError::InvalidCorpus(format!("reference manifest is invalid JSON: {err}"))
            })?;

        if manifest.cards.is_empty() {
            return Err(RecognizerError::InvalidCorpus(
                "reference manifest contains no cards".to_string(),
            ));
        }

        let mut seen_ids = HashSet::new();
        let mut cards = Vec::with_capacity(manifest.cards.len());

        for (index, raw_card) in manifest.cards.into_iter().enumerate() {
            let oracle_card_id = required_field(raw_card.oracle_card_id, index, "oracle_card_id")?;
            let name = required_field(raw_card.name, index, "name")?;
            let image_path = required_field(raw_card.image_path, index, "image_path")?;

            if !seen_ids.insert(oracle_card_id.clone()) {
                return Err(RecognizerError::InvalidCorpus(format!(
                    "reference manifest contains duplicate oracle_card_id {oracle_card_id}"
                )));
            }

            let resolved_image_path = manifest_dir.join(&image_path);
            let fingerprint = load_reference_fingerprint(&resolved_image_path)?;

            cards.push(ReferenceCard {
                oracle_card_id,
                name,
                image_path: resolved_image_path,
                fingerprint,
            });
        }

        let expected_aspect_ratio = cards
            .iter()
            .map(|card| card.fingerprint.aspect_ratio)
            .sum::<f32>()
            / cards.len() as f32;

        Ok(Self {
            cards,
            expected_aspect_ratio,
        })
    }

    pub fn cards(&self) -> &[ReferenceCard] {
        &self.cards
    }

    pub fn expected_aspect_ratio(&self) -> f32 {
        self.expected_aspect_ratio
    }
}

#[derive(Debug, Deserialize)]
struct ReferenceManifest {
    cards: Vec<RawReferenceCard>,
}

#[derive(Debug, Deserialize)]
struct RawReferenceCard {
    oracle_card_id: Option<String>,
    name: Option<String>,
    image_path: Option<String>,
}

fn required_field(
    value: Option<String>,
    index: usize,
    field: &'static str,
) -> Result<String, RecognizerError> {
    match value.map(|value| value.trim().to_string()) {
        Some(value) if !value.is_empty() => Ok(value),
        _ => Err(RecognizerError::InvalidCorpus(format!(
            "reference manifest card[{index}] is missing {field}"
        ))),
    }
}

fn load_reference_fingerprint(path: &Path) -> Result<Fingerprint, RecognizerError> {
    let reader = image::ImageReader::open(path).map_err(|err| {
        RecognizerError::InvalidCorpus(format!(
            "reference image could not be read at {}: {err}",
            path.display()
        ))
    })?;

    let reader = reader.with_guessed_format().map_err(|err| {
        RecognizerError::InvalidCorpus(format!(
            "reference image format could not be determined at {}: {err}",
            path.display()
        ))
    })?;

    let image = reader.decode().map_err(|err| {
        RecognizerError::InvalidCorpus(format!(
            "reference image could not be decoded at {}: {err}",
            path.display()
        ))
    })?;

    Ok(Fingerprint::from_image(&image))
}

use std::fs;
use std::path::{Path, PathBuf};

use base64::Engine as _;
use serde::{Deserialize, Serialize};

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
        let manifest = read_reference_manifest(manifest_path)?;

        if manifest.cards.is_empty() {
            return Err(RecognizerError::InvalidCorpus(
                "reference manifest contains no cards".to_string(),
            ));
        }

        let mut cards = Vec::with_capacity(manifest.cards.len());

        for (index, raw_card) in manifest.cards.into_iter().enumerate() {
            let oracle_card_id = required_field(raw_card.oracle_card_id, index, "oracle_card_id")?;
            let name = required_field(raw_card.name, index, "name")?;
            let image_path = required_field(raw_card.image_path, index, "image_path")?;
            let resolved_image_path = manifest_dir.join(&image_path);
            let fingerprint = match raw_card.fingerprint {
                Some(raw_fingerprint) => raw_fingerprint.into_fingerprint(index)?,
                None => load_reference_fingerprint(&resolved_image_path)?,
            };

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

pub fn compile_reference_manifest(
    source_manifest_path: impl AsRef<Path>,
    output_path: impl AsRef<Path>,
) -> Result<usize, RecognizerError> {
    let source_manifest_path = source_manifest_path.as_ref();
    let manifest_dir = source_manifest_path
        .parent()
        .unwrap_or_else(|| Path::new("."));
    let manifest = read_reference_manifest(source_manifest_path)?;

    if manifest.cards.is_empty() {
        return Err(RecognizerError::InvalidCorpus(
            "reference manifest contains no cards".to_string(),
        ));
    }

    let compiled_cards = manifest
        .cards
        .into_iter()
        .enumerate()
        .map(|(index, raw_card)| {
            let oracle_card_id = required_field(raw_card.oracle_card_id, index, "oracle_card_id")?;
            let name = required_field(raw_card.name, index, "name")?;
            let image_path = required_field(raw_card.image_path, index, "image_path")?;
            let resolved_image_path = manifest_dir.join(&image_path);

            let fingerprint = match raw_card.fingerprint {
                Some(raw_fingerprint) => raw_fingerprint.into_fingerprint(index)?,
                None => load_reference_fingerprint(&resolved_image_path)?,
            };

            Ok(RawReferenceCard {
                oracle_card_id: Some(oracle_card_id),
                name: Some(name),
                image_path: Some(image_path),
                fingerprint: Some(RawFingerprint::from_fingerprint(&fingerprint)),
            })
        })
        .collect::<Result<Vec<_>, RecognizerError>>()?;

    let output_path = output_path.as_ref();

    if let Some(parent) = output_path.parent() {
        fs::create_dir_all(parent)?;
    }

    let payload = ReferenceManifest {
        cards: compiled_cards,
    };

    let serialized =
        serde_json::to_string_pretty(&payload).map_err(RecognizerError::JsonSerialize)?;
    fs::write(output_path, serialized)?;

    Ok(payload.cards.len())
}

#[derive(Debug, Deserialize, Serialize)]
struct ReferenceManifest {
    cards: Vec<RawReferenceCard>,
}

#[derive(Debug, Deserialize, Serialize)]
struct RawReferenceCard {
    oracle_card_id: Option<String>,
    name: Option<String>,
    image_path: Option<String>,
    #[serde(skip_serializing_if = "Option::is_none")]
    fingerprint: Option<RawFingerprint>,
}

#[derive(Debug, Clone, Deserialize, Serialize)]
struct RawFingerprint {
    difference_hash_hex: String,
    normalized_pixels_base64: String,
    aspect_ratio: f32,
}

impl RawFingerprint {
    fn into_fingerprint(self, index: usize) -> Result<Fingerprint, RecognizerError> {
        let difference_hash =
            u64::from_str_radix(self.difference_hash_hex.trim(), 16).map_err(|_| {
                RecognizerError::InvalidCorpus(format!(
                "reference manifest card[{index}] has an invalid fingerprint difference_hash_hex"
            ))
            })?;

        let normalized_pixels = base64::engine::general_purpose::STANDARD
            .decode(self.normalized_pixels_base64.trim())
            .map_err(|_| {
                RecognizerError::InvalidCorpus(format!(
                    "reference manifest card[{index}] has an invalid fingerprint normalized_pixels_base64"
                ))
            })?;

        Fingerprint::from_parts(difference_hash, normalized_pixels, self.aspect_ratio).map_err(
            |message| {
                RecognizerError::InvalidCorpus(format!(
                    "reference manifest card[{index}] has an invalid fingerprint: {message}"
                ))
            },
        )
    }

    fn from_fingerprint(fingerprint: &Fingerprint) -> Self {
        Self {
            difference_hash_hex: format!("{:016x}", fingerprint.difference_hash()),
            normalized_pixels_base64: base64::engine::general_purpose::STANDARD
                .encode(fingerprint.normalized_pixels()),
            aspect_ratio: fingerprint.aspect_ratio,
        }
    }
}

fn read_reference_manifest(manifest_path: &Path) -> Result<ReferenceManifest, RecognizerError> {
    let manifest_contents = fs::read_to_string(manifest_path)?;

    serde_json::from_str(&manifest_contents).map_err(|err| {
        RecognizerError::InvalidCorpus(format!("reference manifest is invalid JSON: {err}"))
    })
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

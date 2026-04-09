use std::cmp::Ordering;
use std::collections::HashMap;

use image::imageops::FilterType;
use image::DynamicImage;

use crate::reference::{ReferenceCard, ReferenceCorpus};

const HASH_WIDTH: u32 = 9;
const HASH_HEIGHT: u32 = 8;
const NORMALIZED_WIDTH: u32 = 32;
const NORMALIZED_HEIGHT: u32 = 32;
const HASH_BITS: f32 = (HASH_HEIGHT * (HASH_WIDTH - 1)) as f32;
const MAX_ASPECT_RATIO_DELTA: f32 = 0.05;

#[derive(Debug, Clone)]
pub struct Fingerprint {
    difference_hash: u64,
    normalized_pixels: Vec<u8>,
    pub aspect_ratio: f32,
}

impl Fingerprint {
    pub fn from_image(image: &DynamicImage) -> Self {
        let width = image.width().max(1);
        let height = image.height().max(1);
        let aspect_ratio = width as f32 / height as f32;
        let normalized_pixels = image
            .resize_exact(NORMALIZED_WIDTH, NORMALIZED_HEIGHT, FilterType::Triangle)
            .to_luma8()
            .into_raw();
        let difference_hash = build_difference_hash(image);

        Self {
            difference_hash,
            normalized_pixels,
            aspect_ratio,
        }
    }

    pub fn from_parts(
        difference_hash: u64,
        normalized_pixels: Vec<u8>,
        aspect_ratio: f32,
    ) -> Result<Self, String> {
        if normalized_pixels.len() != (NORMALIZED_WIDTH * NORMALIZED_HEIGHT) as usize {
            return Err(format!(
                "normalized_pixels must contain exactly {} bytes",
                NORMALIZED_WIDTH * NORMALIZED_HEIGHT
            ));
        }

        if !aspect_ratio.is_finite() || aspect_ratio <= 0.0 {
            return Err("aspect_ratio must be a finite positive number".to_string());
        }

        Ok(Self {
            difference_hash,
            normalized_pixels,
            aspect_ratio,
        })
    }

    pub fn difference_hash(&self) -> u64 {
        self.difference_hash
    }

    pub fn normalized_pixels(&self) -> &[u8] {
        &self.normalized_pixels
    }
}

#[derive(Debug, Clone, PartialEq)]
pub struct ScoredReference {
    pub oracle_card_id: String,
    pub name: String,
    pub confidence: f32,
    pub hash_similarity: f32,
    pub pixel_similarity: f32,
}

#[derive(Debug, Clone, PartialEq)]
pub enum RecognitionDecision {
    Match(ScoredReference),
    NoMatch(NoMatchDetails),
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum NoMatchReason {
    DegradedQuality,
    AmbiguousMatch,
    FramingFailure,
}

impl NoMatchReason {
    pub fn code(self) -> &'static str {
        match self {
            NoMatchReason::DegradedQuality => "degraded_quality",
            NoMatchReason::AmbiguousMatch => "ambiguous_match",
            NoMatchReason::FramingFailure => "framing_failure",
        }
    }
}

#[derive(Debug, Clone, PartialEq)]
pub struct NoMatchDetails {
    pub best: Option<ScoredReference>,
    pub confidence: f32,
    pub reason: NoMatchReason,
    pub message: String,
}

pub fn decide(
    image: &DynamicImage,
    corpus: &ReferenceCorpus,
    confidence_threshold: f32,
    runner_up_margin: f32,
) -> RecognitionDecision {
    let upload = Fingerprint::from_image(image);
    let expected_aspect_ratio = corpus.expected_aspect_ratio();

    if (upload.aspect_ratio - expected_aspect_ratio).abs() > MAX_ASPECT_RATIO_DELTA {
        return RecognitionDecision::NoMatch(NoMatchDetails {
            best: None,
            confidence: 0.0,
            reason: NoMatchReason::FramingFailure,
            message: format!(
                "Image aspect ratio {:.3} does not look like a full card frame (expected about {:.3}).",
                upload.aspect_ratio, expected_aspect_ratio
            ),
        });
    }

    let mut scores_by_oracle = HashMap::new();

    for reference in corpus.cards().iter() {
        let scored = score_reference(reference, &upload);
        let oracle_card_id = scored.oracle_card_id.clone();

        match scores_by_oracle.get(&oracle_card_id) {
            Some(existing) if !candidate_precedes(&scored, existing) => {}
            _other => {
                scores_by_oracle.insert(oracle_card_id, scored);
            }
        }
    }

    let mut scores = scores_by_oracle.into_values().collect::<Vec<_>>();

    scores.sort_by(compare_scored_references);

    let Some(best) = scores.first().cloned() else {
        return RecognitionDecision::NoMatch(NoMatchDetails {
            best: None,
            confidence: 0.0,
            reason: NoMatchReason::DegradedQuality,
            message: "Reference corpus was empty after loading.".to_string(),
        });
    };

    let runner_up = scores.get(1).cloned();
    let observed_margin = runner_up
        .as_ref()
        .map(|candidate| (best.confidence - candidate.confidence).max(0.0))
        .unwrap_or(1.0);

    let confident_enough = best.confidence >= confidence_threshold;
    let clear_margin = observed_margin >= runner_up_margin;

    if confident_enough && clear_margin {
        return RecognitionDecision::Match(best);
    }

    RecognitionDecision::NoMatch(NoMatchDetails {
        confidence: best.confidence,
        reason: classify_no_match_reason(runner_up.as_ref(), observed_margin, runner_up_margin),
        message: no_match_message(
            &best,
            runner_up.as_ref(),
            confidence_threshold,
            runner_up_margin,
            observed_margin,
        ),
        best: Some(best),
    })
}

fn build_difference_hash(image: &DynamicImage) -> u64 {
    let grayscale = image
        .resize_exact(HASH_WIDTH, HASH_HEIGHT, FilterType::Triangle)
        .to_luma8();
    let mut hash = 0_u64;

    for row in 0..HASH_HEIGHT {
        for col in 0..(HASH_WIDTH - 1) {
            hash <<= 1;

            let left = grayscale.get_pixel(col, row).0[0];
            let right = grayscale.get_pixel(col + 1, row).0[0];

            if left > right {
                hash |= 1;
            }
        }
    }

    hash
}

fn score_reference(reference: &ReferenceCard, upload: &Fingerprint) -> ScoredReference {
    let hash_distance =
        (reference.fingerprint.difference_hash ^ upload.difference_hash).count_ones();
    let hash_similarity = 1.0 - (hash_distance as f32 / HASH_BITS);

    let pixel_distance = reference
        .fingerprint
        .normalized_pixels
        .iter()
        .zip(upload.normalized_pixels.iter())
        .map(|(left, right)| left.abs_diff(*right) as f32)
        .sum::<f32>()
        / reference.fingerprint.normalized_pixels.len() as f32;
    let pixel_similarity = 1.0 - (pixel_distance / 255.0);
    let confidence = (hash_similarity * pixel_similarity).clamp(0.0, 1.0);

    ScoredReference {
        oracle_card_id: reference.oracle_card_id.clone(),
        name: reference.name.clone(),
        confidence,
        hash_similarity,
        pixel_similarity,
    }
}

fn compare_scored_references(left: &ScoredReference, right: &ScoredReference) -> Ordering {
    descending(left.confidence, right.confidence)
        .then_with(|| descending(left.hash_similarity, right.hash_similarity))
        .then_with(|| descending(left.pixel_similarity, right.pixel_similarity))
        .then_with(|| left.oracle_card_id.cmp(&right.oracle_card_id))
}

fn candidate_precedes(left: &ScoredReference, right: &ScoredReference) -> bool {
    matches!(compare_scored_references(left, right), Ordering::Less)
}

fn descending(left: f32, right: f32) -> Ordering {
    right.partial_cmp(&left).unwrap_or(Ordering::Equal)
}

fn classify_no_match_reason(
    runner_up: Option<&ScoredReference>,
    observed_margin: f32,
    runner_up_margin: f32,
) -> NoMatchReason {
    if runner_up.is_some() && observed_margin < runner_up_margin {
        NoMatchReason::AmbiguousMatch
    } else {
        NoMatchReason::DegradedQuality
    }
}

fn no_match_message(
    best: &ScoredReference,
    runner_up: Option<&ScoredReference>,
    confidence_threshold: f32,
    runner_up_margin: f32,
    observed_margin: f32,
) -> String {
    let mut reasons = Vec::new();

    if best.confidence < confidence_threshold {
        reasons.push(format!(
            "best score {:.3} stayed below threshold {:.3}",
            best.confidence, confidence_threshold
        ));
    }

    if let Some(runner_up) = runner_up {
        if observed_margin < runner_up_margin {
            reasons.push(format!(
                "runner-up {} was too close at margin {:.3} (required {:.3})",
                runner_up.name, observed_margin, runner_up_margin
            ));
        }
    }

    if reasons.is_empty() {
        format!(
            "Best local reference was {}, but the upload still did not clear the conservative match gate.",
            best.name
        )
    } else {
        format!(
            "Best local reference was {} (score {:.3}); {}.",
            best.name,
            best.confidence,
            reasons.join("; ")
        )
    }
}

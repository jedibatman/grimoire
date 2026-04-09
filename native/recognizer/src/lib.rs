pub mod reference;
pub mod scoring;

use std::env;
use std::path::{Path, PathBuf};

use image::GenericImageView;
use serde::{Deserialize, Serialize};
use thiserror::Error;

use crate::reference::compile_reference_manifest;
use crate::reference::ReferenceCorpus;
use crate::scoring::RecognitionDecision;

pub const RUNTIME_NAME: &str = "recognizer";
pub const REFERENCE_MANIFEST_ENV: &str = "GRIMOIRE_RECOGNITION_REFERENCE_MANIFEST_PATH";
pub const CONFIDENCE_THRESHOLD_ENV: &str = "GRIMOIRE_RECOGNITION_CONFIDENCE_THRESHOLD";
pub const RUNNER_UP_MARGIN_ENV: &str = "GRIMOIRE_RECOGNITION_RUNNER_UP_MARGIN";

#[derive(Debug, Clone)]
pub struct RuntimeSettings {
    pub reference_manifest_path: PathBuf,
    pub confidence_threshold: f32,
    pub runner_up_margin: f32,
}

impl RuntimeSettings {
    pub fn new(
        reference_manifest_path: impl AsRef<Path>,
        confidence_threshold: f32,
        runner_up_margin: f32,
    ) -> Result<Self, RecognizerError> {
        let reference_manifest_path = reference_manifest_path.as_ref().to_path_buf();

        if !reference_manifest_path.is_file() {
            return Err(RecognizerError::InvalidConfig(format!(
                "{REFERENCE_MANIFEST_ENV} must point to an existing file"
            )));
        }

        validate_unit_interval(confidence_threshold, CONFIDENCE_THRESHOLD_ENV)?;
        validate_unit_interval(runner_up_margin, RUNNER_UP_MARGIN_ENV)?;

        Ok(Self {
            reference_manifest_path,
            confidence_threshold,
            runner_up_margin,
        })
    }

    pub fn from_env() -> Result<Self, RecognizerError> {
        let reference_manifest_path =
            env::var(REFERENCE_MANIFEST_ENV).map_err(|_| missing_env(REFERENCE_MANIFEST_ENV))?;
        let confidence_threshold = parse_env_unit_interval(CONFIDENCE_THRESHOLD_ENV)?;
        let runner_up_margin = parse_env_unit_interval(RUNNER_UP_MARGIN_ENV)?;

        Self::new(
            PathBuf::from(reference_manifest_path),
            confidence_threshold,
            runner_up_margin,
        )
    }
}

#[derive(Debug, Deserialize, PartialEq, Eq)]
pub struct RecognizeRequest {
    #[serde(default)]
    pub image_path: String,
    #[serde(default)]
    pub mime_type: Option<String>,
    #[serde(default)]
    pub source: Option<String>,
}

#[derive(Debug, Serialize, Deserialize, PartialEq)]
pub struct RecognizeResponse {
    pub status: String,
    #[serde(skip_serializing_if = "Option::is_none")]
    pub oracle_card_id: Option<String>,
    #[serde(skip_serializing_if = "Option::is_none")]
    pub name: Option<String>,
    #[serde(skip_serializing_if = "Option::is_none")]
    pub confidence: Option<f32>,
    #[serde(skip_serializing_if = "Option::is_none")]
    pub failure_reason: Option<String>,
    #[serde(skip_serializing_if = "Option::is_none")]
    pub message: Option<String>,
    #[serde(skip_serializing_if = "Option::is_none")]
    pub runtime: Option<String>,
    #[serde(skip_serializing_if = "Option::is_none")]
    pub width: Option<u32>,
    #[serde(skip_serializing_if = "Option::is_none")]
    pub height: Option<u32>,
}

#[derive(Debug, Serialize, PartialEq, Eq)]
pub struct HealthResponse {
    pub status: &'static str,
    pub runtime: &'static str,
}

#[derive(Debug, Serialize, PartialEq, Eq)]
pub struct CompileCorpusResponse {
    pub status: &'static str,
    pub runtime: &'static str,
    pub compiled_cards: usize,
    pub output_path: String,
}

#[derive(Debug, Serialize, PartialEq, Eq)]
pub struct ErrorEnvelope {
    pub status: &'static str,
    pub reason: &'static str,
    pub message: String,
}

#[derive(Debug, Error)]
pub enum RecognizerError {
    #[error("invalid JSON request: {0}")]
    InvalidJson(serde_json::Error),
    #[error("invalid request: {0}")]
    InvalidRequest(&'static str),
    #[error("I/O failed: {0}")]
    Io(#[from] std::io::Error),
    #[error("image data could not be decoded: {0}")]
    ImageDecode(#[from] image::ImageError),
    #[error("recognizer configuration is invalid: {0}")]
    InvalidConfig(String),
    #[error("reference corpus is invalid: {0}")]
    InvalidCorpus(String),
    #[error("response JSON could not be serialized: {0}")]
    JsonSerialize(serde_json::Error),
    #[error("unknown command: {0}")]
    UnknownCommand(String),
}

pub fn health_response() -> HealthResponse {
    HealthResponse {
        status: "ok",
        runtime: RUNTIME_NAME,
    }
}

pub fn parse_recognize_request(input: &str) -> Result<RecognizeRequest, RecognizerError> {
    let request: RecognizeRequest =
        serde_json::from_str(input).map_err(RecognizerError::InvalidJson)?;

    if request.image_path.trim().is_empty() {
        return Err(RecognizerError::InvalidRequest("image_path is required"));
    }

    if let Some(mime_type) = request.mime_type.as_deref() {
        if !mime_type.starts_with("image/") {
            return Err(RecognizerError::InvalidRequest(
                "mime_type must be an image/* value",
            ));
        }
    }

    Ok(request)
}

pub fn recognize(request: &RecognizeRequest) -> Result<RecognizeResponse, RecognizerError> {
    let settings = RuntimeSettings::from_env()?;
    recognize_with_settings(request, &settings)
}

pub fn recognize_with_settings(
    request: &RecognizeRequest,
    settings: &RuntimeSettings,
) -> Result<RecognizeResponse, RecognizerError> {
    let reader = image::ImageReader::open(&request.image_path)?.with_guessed_format()?;
    let image = reader.decode()?;
    let (width, height) = image.dimensions();
    let corpus = ReferenceCorpus::load(&settings.reference_manifest_path)?;

    let response = match scoring::decide(
        &image,
        &corpus,
        settings.confidence_threshold,
        settings.runner_up_margin,
    ) {
        RecognitionDecision::Match(candidate) => RecognizeResponse {
            status: "match".to_string(),
            oracle_card_id: Some(candidate.oracle_card_id),
            name: Some(candidate.name),
            confidence: Some(round_metric(candidate.confidence)),
            failure_reason: None,
            message: None,
            runtime: Some(RUNTIME_NAME.to_string()),
            width: Some(width),
            height: Some(height),
        },
        RecognitionDecision::NoMatch(details) => RecognizeResponse {
            status: "no_match".to_string(),
            oracle_card_id: details
                .best
                .as_ref()
                .map(|candidate| candidate.oracle_card_id.clone()),
            name: details
                .best
                .as_ref()
                .map(|candidate| candidate.name.clone()),
            confidence: Some(round_metric(details.confidence)),
            failure_reason: Some(details.reason.code().to_string()),
            message: Some(details.message),
            runtime: Some(RUNTIME_NAME.to_string()),
            width: Some(width),
            height: Some(height),
        },
    };

    Ok(response)
}

pub fn handle_health() -> Result<String, RecognizerError> {
    serde_json::to_string(&health_response()).map_err(RecognizerError::JsonSerialize)
}

pub fn handle_recognize(input: &str) -> Result<String, RecognizerError> {
    let request = parse_recognize_request(input)?;
    let response = recognize(&request)?;
    serde_json::to_string(&response).map_err(RecognizerError::JsonSerialize)
}

pub fn handle_compile_corpus(
    source_manifest_path: impl AsRef<Path>,
    output_path: impl AsRef<Path>,
) -> Result<String, RecognizerError> {
    let output_path = output_path.as_ref().to_path_buf();
    let compiled_cards = compile_reference_manifest(source_manifest_path, &output_path)?;

    let response = CompileCorpusResponse {
        status: "ok",
        runtime: RUNTIME_NAME,
        compiled_cards,
        output_path: output_path.display().to_string(),
    };

    serde_json::to_string(&response).map_err(RecognizerError::JsonSerialize)
}

pub fn render_error(err: &RecognizerError) -> String {
    serde_json::to_string(&ErrorEnvelope {
        status: "error",
        reason: err.reason_code(),
        message: err.to_string(),
    })
    .expect("error envelope should serialize")
}

impl RecognizerError {
    pub fn reason_code(&self) -> &'static str {
        match self {
            RecognizerError::InvalidJson(_) => "invalid_json",
            RecognizerError::InvalidRequest(_) => "invalid_request",
            RecognizerError::Io(_) => "io_error",
            RecognizerError::ImageDecode(_) => "image_decode_error",
            RecognizerError::InvalidConfig(_) => "invalid_config",
            RecognizerError::InvalidCorpus(_) => "invalid_corpus",
            RecognizerError::JsonSerialize(_) => "json_error",
            RecognizerError::UnknownCommand(_) => "unknown_command",
        }
    }
}

fn parse_env_unit_interval(key: &'static str) -> Result<f32, RecognizerError> {
    let raw = env::var(key).map_err(|_| missing_env(key))?;
    let value = raw.parse::<f32>().map_err(|_| {
        RecognizerError::InvalidConfig(format!("{key} must be a number between 0.0 and 1.0"))
    })?;

    validate_unit_interval(value, key)?;
    Ok(value)
}

fn validate_unit_interval(value: f32, key: &'static str) -> Result<(), RecognizerError> {
    if value.is_finite() && (0.0..=1.0).contains(&value) {
        Ok(())
    } else {
        Err(RecognizerError::InvalidConfig(format!(
            "{key} must be between 0.0 and 1.0"
        )))
    }
}

fn missing_env(key: &'static str) -> RecognizerError {
    RecognizerError::InvalidConfig(format!("missing required environment variable {key}"))
}

fn round_metric(value: f32) -> f32 {
    ((value.clamp(0.0, 1.0) * 10_000.0).round()) / 10_000.0
}

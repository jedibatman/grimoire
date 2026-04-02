use image::GenericImageView;
use serde::{Deserialize, Serialize};
use thiserror::Error;

pub const RUNTIME_NAME: &str = "recognizer";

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
pub struct ErrorEnvelope {
    pub status: &'static str,
    pub reason: &'static str,
    pub message: String,
}

#[derive(Debug, Error)]
pub enum RecognizerError {
    #[error("invalid JSON request: {0}")]
    InvalidJson(#[from] serde_json::Error),
    #[error("invalid request: {0}")]
    InvalidRequest(&'static str),
    #[error("image file could not be read: {0}")]
    Io(#[from] std::io::Error),
    #[error("image data could not be decoded: {0}")]
    ImageDecode(#[from] image::ImageError),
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
    let request: RecognizeRequest = serde_json::from_str(input)?;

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
    let reader = image::ImageReader::open(&request.image_path)?.with_guessed_format()?;
    let image = reader.decode()?;
    let (width, height) = image.dimensions();

    Ok(RecognizeResponse {
        status: "no_match".to_string(),
        oracle_card_id: None,
        name: None,
        confidence: Some(0.0),
        failure_reason: Some("pipeline_not_implemented".to_string()),
        message: Some(
            "Runtime shell validated the image, but no recognition pipeline is implemented yet."
                .to_string(),
        ),
        runtime: Some(RUNTIME_NAME.to_string()),
        width: Some(width),
        height: Some(height),
    })
}

pub fn handle_health() -> Result<String, RecognizerError> {
    Ok(serde_json::to_string(&health_response())?)
}

pub fn handle_recognize(input: &str) -> Result<String, RecognizerError> {
    let request = parse_recognize_request(input)?;
    let response = recognize(&request)?;
    Ok(serde_json::to_string(&response)?)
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
            RecognizerError::UnknownCommand(_) => "unknown_command",
        }
    }
}

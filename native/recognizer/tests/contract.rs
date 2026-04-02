use std::fs;

use image::{ImageBuffer, Rgba};
use recognizer::{handle_health, handle_recognize, parse_recognize_request, recognize, RecognizeResponse, RecognizerError};
use tempfile::tempdir;

#[test]
fn health_returns_stable_ok_payload() {
    let payload = handle_health().expect("health payload");
    assert_eq!(payload, r#"{"status":"ok","runtime":"recognizer"}"#);
}

#[test]
fn recognize_request_parses_expected_fields() {
    let request = parse_recognize_request(
        r#"{"image_path":"/tmp/card.png","mime_type":"image/png","source":"upload"}"#,
    )
    .expect("request should parse");

    assert_eq!(request.image_path, "/tmp/card.png");
    assert_eq!(request.mime_type.as_deref(), Some("image/png"));
    assert_eq!(request.source.as_deref(), Some("upload"));
}

#[test]
fn recognize_serializes_no_match_for_valid_image() {
    let image_path = write_test_png();

    let payload = handle_recognize(
        &format!(
            r#"{{"image_path":"{}","mime_type":"image/png","source":"upload"}}"#,
            image_path.display()
        ),
    )
    .expect("recognize payload");

    let response: RecognizeResponse = serde_json::from_str(&payload).expect("json response");

    assert_eq!(response.status, "no_match");
    assert_eq!(response.failure_reason.as_deref(), Some("pipeline_not_implemented"));
    assert_eq!(response.runtime.as_deref(), Some("recognizer"));
    assert_eq!(response.width, Some(1));
    assert_eq!(response.height, Some(1));
}

#[test]
fn invalid_json_is_rejected() {
    let err = handle_recognize("not-json").expect_err("invalid json should fail");
    assert!(matches!(err, RecognizerError::InvalidJson(_)));
}

#[test]
fn unsupported_mime_type_is_rejected() {
    let image_path = write_test_png();

    let err = parse_recognize_request(&format!(
        r#"{{"image_path":"{}","mime_type":"text/plain"}}"#,
        image_path.display()
    ))
    .expect_err("non-image mime type should fail");

    assert!(matches!(err, RecognizerError::InvalidRequest("mime_type must be an image/* value")));
}

#[test]
fn bad_image_input_fails_honestly() {
    let dir = tempdir().expect("tempdir");
    let path = dir.path().join("not-an-image.png");
    fs::write(&path, b"not an image").expect("write invalid bytes");

    let request = parse_recognize_request(
        &format!(r#"{{"image_path":"{}","mime_type":"image/png"}}"#, path.display()),
    )
    .expect("request should parse");

    let err = recognize(&request).expect_err("invalid image should fail");
    assert!(matches!(err, RecognizerError::ImageDecode(_)));
}

fn write_test_png() -> std::path::PathBuf {
    let persisted = std::env::temp_dir().join(format!(
        "grimoire-recognizer-{}.png",
        std::process::id()
    ));

    let image = ImageBuffer::<Rgba<u8>, Vec<u8>>::from_pixel(1, 1, Rgba([0, 0, 0, 255]));
    image.save(&persisted).expect("save png");
    persisted
}

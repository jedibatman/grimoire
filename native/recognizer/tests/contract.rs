use std::fs;
use std::io::Write;
use std::path::{Path, PathBuf};
use std::process::{Command, Output, Stdio};

use image::{ImageBuffer, Rgba};
use recognizer::reference::{compile_reference_manifest, ReferenceCorpus};
use recognizer::{
    handle_health, parse_recognize_request, recognize_with_settings, RecognizeRequest,
    RecognizeResponse, RecognizerError, RuntimeSettings, CONFIDENCE_THRESHOLD_ENV,
    REFERENCE_MANIFEST_ENV, RUNNER_UP_MARGIN_ENV,
};
use serde_json::{json, Value};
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
fn recognize_matches_clear_lightning_bolt_fixture() {
    let response = recognize_fixture("clear-lightning-bolt.png", &default_runtime_settings());

    assert_eq!(response.status, "match");
    assert_eq!(
        response.oracle_card_id.as_deref(),
        Some("10000000-0000-0000-0000-000000000001")
    );
    assert_eq!(response.name.as_deref(), Some("Lightning Bolt"));
    assert!(response.confidence.expect("confidence") >= 0.92);
    assert_eq!(response.failure_reason, None);
    assert_eq!(response.message, None);
    assert_eq!(response.runtime.as_deref(), Some("recognizer"));
    assert_eq!(response.width, Some(488));
    assert_eq!(response.height, Some(680));
}

#[test]
fn recognize_matches_clear_lightning_strike_fixture_without_misreporting_bolt() {
    let response = recognize_fixture("clear-lightning-strike.png", &default_runtime_settings());

    assert_eq!(response.status, "match");
    assert_eq!(
        response.oracle_card_id.as_deref(),
        Some("10000000-0000-0000-0000-000000000002")
    );
    assert_eq!(response.name.as_deref(), Some("Lightning Strike"));
    assert_ne!(response.name.as_deref(), Some("Lightning Bolt"));
    assert!(response.confidence.expect("confidence") >= 0.92);
}

#[test]
fn recognize_matches_clear_delver_fixture() {
    let response = recognize_fixture("clear-delver-of-secrets.png", &default_runtime_settings());

    assert_eq!(response.status, "match");
    assert_eq!(
        response.oracle_card_id.as_deref(),
        Some("10000000-0000-0000-0000-000000000003")
    );
    assert_eq!(response.name.as_deref(), Some("Delver of Secrets"));
    assert!(response.confidence.expect("confidence") >= 0.92);
}

#[test]
fn degraded_bolt_returns_structured_degraded_quality_no_match() {
    let response = recognize_fixture("glare-lightning-bolt.png", &default_runtime_settings());

    assert_eq!(response.status, "no_match");
    assert_eq!(response.failure_reason.as_deref(), Some("degraded_quality"));
    assert_eq!(response.name.as_deref(), Some("Lightning Bolt"));
    assert_eq!(
        response.oracle_card_id.as_deref(),
        Some("10000000-0000-0000-0000-000000000001")
    );
    assert!(response.confidence.expect("confidence") < 0.92);
    assert!(response
        .message
        .as_deref()
        .expect("message")
        .contains("below threshold"));
}

#[test]
fn ambiguous_fixture_returns_structured_ambiguous_no_match() {
    let response = recognize_fixture(
        "ambiguous-lightning-bolt-strike.png",
        &default_runtime_settings(),
    );

    assert_eq!(response.status, "no_match");
    assert_eq!(response.failure_reason.as_deref(), Some("ambiguous_match"));
    assert_eq!(response.name.as_deref(), Some("Lightning Bolt"));
    assert_eq!(
        response.oracle_card_id.as_deref(),
        Some("10000000-0000-0000-0000-000000000001")
    );
    assert!(response.confidence.expect("confidence") < 0.92);
    assert!(response
        .message
        .as_deref()
        .expect("message")
        .contains("runner-up Lightning Strike was too close"));
}

#[test]
fn framing_failure_returns_no_match_without_guessing() {
    let response = recognize_fixture("cropped-lightning-bolt.png", &default_runtime_settings());

    assert_eq!(response.status, "no_match");
    assert_eq!(response.failure_reason.as_deref(), Some("framing_failure"));
    assert_eq!(response.name, None);
    assert_eq!(response.oracle_card_id, None);
    assert_eq!(response.confidence, Some(0.0));
    assert_eq!(response.width, Some(488));
    assert_eq!(response.height, Some(600));
    assert!(response
        .message
        .as_deref()
        .expect("message")
        .contains("aspect ratio"));
}

#[test]
fn invalid_json_is_rejected() {
    let err = parse_recognize_request("not-json").expect_err("invalid json should fail");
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

    assert!(matches!(
        err,
        RecognizerError::InvalidRequest("mime_type must be an image/* value")
    ));
}

#[test]
fn bad_image_input_fails_honestly() {
    let dir = tempdir().expect("tempdir");
    let path = dir.path().join("not-an-image.png");
    fs::write(&path, b"not an image").expect("write invalid bytes");

    let err = recognize_image_result(&path, &default_runtime_settings())
        .expect_err("invalid image should fail");
    assert!(matches!(err, RecognizerError::ImageDecode(_)));
}

#[test]
fn empty_reference_manifest_is_rejected() {
    let dir = tempdir().expect("tempdir");
    let manifest_path = dir.path().join("manifest.json");
    fs::write(&manifest_path, json!({"cards": []}).to_string()).expect("write manifest");

    let err = ReferenceCorpus::load(&manifest_path).expect_err("empty corpus should fail");

    assert!(
        matches!(err, RecognizerError::InvalidCorpus(message) if message.contains("contains no cards"))
    );
}

#[test]
fn malformed_reference_manifest_entry_is_rejected() {
    let dir = tempdir().expect("tempdir");
    let manifest_path = dir.path().join("manifest.json");
    fs::write(
        &manifest_path,
        json!({
            "cards": [
                {
                    "oracle_card_id": "10000000-0000-0000-0000-000000009999",
                    "image_path": "missing-name.png"
                }
            ]
        })
        .to_string(),
    )
    .expect("write manifest");

    let err = ReferenceCorpus::load(&manifest_path).expect_err("malformed manifest should fail");

    assert!(
        matches!(err, RecognizerError::InvalidCorpus(message) if message.contains("missing name"))
    );
}

#[test]
fn corrupt_reference_image_is_rejected() {
    let dir = tempdir().expect("tempdir");
    let manifest_path = dir.path().join("manifest.json");
    let corrupt_path = dir.path().join("corrupt.png");
    fs::write(&corrupt_path, b"this is not png data").expect("write corrupt bytes");
    fs::write(
        &manifest_path,
        json!({
            "cards": [
                {
                    "oracle_card_id": "10000000-0000-0000-0000-000000009999",
                    "name": "Broken Reference",
                    "image_path": "corrupt.png"
                }
            ]
        })
        .to_string(),
    )
    .expect("write manifest");

    let err =
        ReferenceCorpus::load(&manifest_path).expect_err("corrupt reference image should fail");

    assert!(
        matches!(err, RecognizerError::InvalidCorpus(message) if message.contains("could not be decoded"))
    );
}

#[test]
fn duplicate_oracle_references_are_collapsed_to_one_candidate() {
    let dir = tempdir().expect("tempdir");
    let manifest_path = dir.path().join("duplicate-oracle-manifest.json");
    fs::write(
        &manifest_path,
        json!({
            "cards": [
                {
                    "oracle_card_id": "10000000-0000-0000-0000-000000000010",
                    "name": "Lightning Bolt Alpha",
                    "image_path": bolt_reference_path()
                },
                {
                    "oracle_card_id": "10000000-0000-0000-0000-000000000010",
                    "name": "Lightning Bolt Beta",
                    "image_path": bolt_reference_path()
                },
                {
                    "oracle_card_id": "10000000-0000-0000-0000-000000000012",
                    "name": "Lightning Strike",
                    "image_path": strike_reference_path()
                }
            ]
        })
        .to_string(),
    )
    .expect("write manifest");

    let settings = RuntimeSettings::new(&manifest_path, 0.92, 0.05).expect("runtime settings");
    let response = recognize_fixture("clear-lightning-bolt.png", &settings);

    assert_eq!(response.status, "match");
    assert_eq!(
        response.oracle_card_id.as_deref(),
        Some("10000000-0000-0000-0000-000000000010")
    );
    assert_eq!(response.name.as_deref(), Some("Lightning Bolt Alpha"));
    assert!(response.confidence.expect("confidence") >= 0.92);
}

#[test]
fn compiled_reference_manifest_loads_without_redecoding_source_images() {
    let dir = tempdir().expect("tempdir");
    let source_manifest_path = dir.path().join("source-manifest.json");
    let compiled_manifest_path = dir.path().join("compiled-manifest.json");
    let copied_reference_path = dir.path().join("bolt-copy.png");

    fs::copy(bolt_reference_path(), &copied_reference_path).expect("copy reference image");

    fs::write(
        &source_manifest_path,
        json!({
            "cards": [
                {
                    "oracle_card_id": "10000000-0000-0000-0000-000000000001",
                    "name": "Lightning Bolt",
                    "image_path": "bolt-copy.png"
                }
            ]
        })
        .to_string(),
    )
    .expect("write manifest");

    let compiled_cards = compile_reference_manifest(&source_manifest_path, &compiled_manifest_path)
        .expect("compile manifest");

    assert_eq!(compiled_cards, 1);
    fs::remove_file(&copied_reference_path).expect("remove copied reference image");

    let corpus = ReferenceCorpus::load(&compiled_manifest_path).expect("load compiled corpus");
    assert_eq!(corpus.cards().len(), 1);
}

#[test]
fn ambiguous_runner_up_returns_structured_ambiguous_no_match() {
    let dir = tempdir().expect("tempdir");
    let manifest_path = dir.path().join("ambiguous-manifest.json");
    fs::write(
        &manifest_path,
        json!({
            "cards": [
                {
                    "oracle_card_id": "10000000-0000-0000-0000-000000000010",
                    "name": "Lightning Bolt A",
                    "image_path": bolt_reference_path()
                },
                {
                    "oracle_card_id": "10000000-0000-0000-0000-000000000011",
                    "name": "Lightning Bolt B",
                    "image_path": bolt_reference_path()
                },
                {
                    "oracle_card_id": "10000000-0000-0000-0000-000000000012",
                    "name": "Lightning Strike",
                    "image_path": strike_reference_path()
                }
            ]
        })
        .to_string(),
    )
    .expect("write manifest");

    let settings = RuntimeSettings::new(&manifest_path, 0.92, 0.05).expect("runtime settings");
    let response = recognize_fixture("clear-lightning-bolt.png", &settings);

    assert_eq!(response.status, "no_match");
    assert_eq!(response.failure_reason.as_deref(), Some("ambiguous_match"));
    assert_eq!(response.name.as_deref(), Some("Lightning Bolt A"));
    assert_eq!(
        response.oracle_card_id.as_deref(),
        Some("10000000-0000-0000-0000-000000000010")
    );
    assert_eq!(response.confidence, Some(1.0));
    assert!(response
        .message
        .as_deref()
        .expect("message")
        .contains("runner-up Lightning Bolt B was too close"));
}

#[test]
fn binary_failure_uses_structured_stderr_json() {
    let output = run_recognize_binary(
        smoke_fixture_path("clear-lightning-bolt.png"),
        repo_root().join("assets/reference/missing-manifest.json"),
        "0.92",
        "0.05",
    );

    assert!(!output.status.success());
    assert!(String::from_utf8(output.stdout)
        .expect("stdout")
        .trim()
        .is_empty());

    let stderr = String::from_utf8(output.stderr).expect("stderr");
    let payload: Value = serde_json::from_str(stderr.trim()).expect("stderr json");

    assert_eq!(payload["status"], "error");
    assert_eq!(payload["reason"], "invalid_config");
    assert!(payload["message"]
        .as_str()
        .expect("message")
        .contains(REFERENCE_MANIFEST_ENV));
}

#[test]
fn successful_binary_invocation_writes_json_only_to_stdout() {
    let output = run_recognize_binary(
        smoke_fixture_path("clear-lightning-bolt.png"),
        reference_manifest_path(),
        "0.92",
        "0.05",
    );

    assert!(output.status.success());
    assert!(String::from_utf8(output.stderr)
        .expect("stderr")
        .trim()
        .is_empty());

    let stdout = String::from_utf8(output.stdout).expect("stdout");
    let response: RecognizeResponse = serde_json::from_str(stdout.trim()).expect("stdout json");

    assert_eq!(response.status, "match");
    assert_eq!(response.name.as_deref(), Some("Lightning Bolt"));
    assert!(response.confidence.expect("confidence") >= 0.92);
}

fn default_runtime_settings() -> RuntimeSettings {
    RuntimeSettings::new(reference_manifest_path(), 0.92, 0.05).expect("runtime settings")
}

fn recognize_fixture(name: &str, settings: &RuntimeSettings) -> RecognizeResponse {
    recognize_image(&smoke_fixture_path(name), settings)
}

fn recognize_image(image_path: &Path, settings: &RuntimeSettings) -> RecognizeResponse {
    recognize_image_result(image_path, settings).expect("recognize response")
}

fn recognize_image_result(
    image_path: &Path,
    settings: &RuntimeSettings,
) -> Result<RecognizeResponse, RecognizerError> {
    let request = RecognizeRequest {
        image_path: image_path.display().to_string(),
        mime_type: Some("image/png".to_string()),
        source: Some("fixture".to_string()),
    };

    recognize_with_settings(&request, settings)
}

fn run_recognize_binary(
    image_path: PathBuf,
    manifest_path: PathBuf,
    threshold: &str,
    margin: &str,
) -> Output {
    let request = json!({
        "image_path": image_path.display().to_string(),
        "mime_type": "image/png",
        "source": "fixture"
    })
    .to_string();

    let mut child = Command::new(env!("CARGO_BIN_EXE_recognizer"))
        .arg("recognize")
        .env(REFERENCE_MANIFEST_ENV, manifest_path)
        .env(CONFIDENCE_THRESHOLD_ENV, threshold)
        .env(RUNNER_UP_MARGIN_ENV, margin)
        .stdin(Stdio::piped())
        .stdout(Stdio::piped())
        .stderr(Stdio::piped())
        .spawn()
        .expect("spawn recognizer binary");

    child
        .stdin
        .as_mut()
        .expect("stdin")
        .write_all(request.as_bytes())
        .expect("write request");

    child.wait_with_output().expect("wait for recognizer")
}

fn reference_manifest_path() -> PathBuf {
    repo_root().join("assets/reference/manifest.json")
}

fn bolt_reference_path() -> String {
    repo_root()
        .join("assets/reference/lightning-bolt.png")
        .display()
        .to_string()
}

fn strike_reference_path() -> String {
    repo_root()
        .join("assets/reference/lightning-strike.png")
        .display()
        .to_string()
}

fn smoke_fixture_path(name: &str) -> PathBuf {
    repo_root()
        .join("../../src/test/support/fixtures/recognition/smoke")
        .join(name)
}

fn repo_root() -> PathBuf {
    PathBuf::from(env!("CARGO_MANIFEST_DIR"))
}

fn write_test_png() -> PathBuf {
    let persisted =
        std::env::temp_dir().join(format!("grimoire-recognizer-{}.png", std::process::id()));

    let image = ImageBuffer::<Rgba<u8>, Vec<u8>>::from_pixel(1, 1, Rgba([0, 0, 0, 255]));
    image.save(&persisted).expect("save png");
    persisted
}

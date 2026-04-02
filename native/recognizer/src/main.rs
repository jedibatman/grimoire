use std::env;
use std::io::{self, Read};
use std::process::ExitCode;

use recognizer::{handle_health, handle_recognize, render_error, RecognizerError};

fn main() -> ExitCode {
    match run() {
        Ok(output) => {
            println!("{output}");
            ExitCode::SUCCESS
        }
        Err(err) => {
            eprintln!("{}", render_error(&err));
            ExitCode::from(1)
        }
    }
}

fn run() -> Result<String, RecognizerError> {
    match env::args().nth(1).as_deref() {
        Some("health") => handle_health(),
        Some("recognize") => {
            let mut input = String::new();
            io::stdin().read_to_string(&mut input)?;
            handle_recognize(&input)
        }
        Some(other) => Err(RecognizerError::UnknownCommand(other.to_string())),
        None => Err(RecognizerError::UnknownCommand("<missing>".to_string())),
    }
}

# Mobile and Computer-Vision Research

## Core Recommendation

Start with a responsive mobile-friendly web experience, not a native app and
not computer vision.

The user’s real problem is not “I need a camera model.” It is:

- I need to add cards fast enough that I actually keep the collection current

Computer vision should only be pursued after the non-camera add flow is already
good and the usage data proves card-entry friction is a top retention problem.

## Delivery Sequence

### Phase 1: Responsive mobile web

Ship first:

- mobile-optimized browse and collection screens
- fast add-card flow using search and recent history
- quick quantity / finish / condition entry
- photo-friendly layouts even before CV exists

This creates the habit loop without needing AI.

### Phase 2: Camera-assisted capture

Add a lighter assist layer before full recognition:

- open camera from mobile web
- capture card images
- upload for later processing or manual confirmation
- use OCR / image hints to narrow candidate matches

This is a safer first CV step than “fully automatic card and condition
recognition.”

### Phase 3: Identification assistance

Once there is enough captured data and UX learning:

- candidate matching from card image
- confidence-ranked recognition
- user confirmation loop
- fallback to search when confidence is low

### Phase 4: Condition evaluation

Condition assessment should come after identification assistance.

Why:

- condition scoring is harder and more subjective
- lighting, sleeves, glare, cropping, and wear patterns make it noisy
- user trust drops quickly if condition is confidently wrong

## Technical Options

## Identification path

Most realistic path:

- collect card images from camera input
- crop card frame if needed
- use OCR plus visual embedding / classification to narrow likely matches
- require human confirmation in the loop

This should be framed as **assisted recognition**, not automatic truth.

## Condition path

Most realistic path:

- start with recommendation or confidence band, not definitive grading
- let the user confirm or override
- train using accepted corrections over time

Potential output:

- “Likely Near Mint / Light Played”
- “Confidence low; confirm manually”

Not:

- “This card is definitely LP 8/10”

## Major Risks

### 1. Data quality

You need a meaningful volume of labeled card images and condition examples.
That is expensive in time even if not expensive in infrastructure.

### 2. UX trust

Bad recognition or bad condition scoring can make the user slower than manual
entry, which defeats the entire point.

### 3. Mobile browser constraints

Responsive web can access the camera, but capture UX, upload latency, and image
handling still need careful tuning.

### 4. Scope explosion

Computer vision can easily become its own product program and delay the more
important question of whether people want the collection product at all.

## Near-Term Value Without Full CV

Before ML, a lot of value can come from:

- very fast search
- recent-card shortcuts
- quantity presets
- bulk add/edit
- print-aware entry
- barcode / set-code helpers if available

These often solve enough friction to validate the product before heavy AI work.

## Recommendation

The realistic path is:

1. responsive mobile site
2. optimized manual/assisted add flow
3. camera capture as an optional helper
4. card-recognition assistance with confirmation
5. later condition suggestions with user override

That sequence gives you the option to add computer vision without making the
entire product dependent on it before market fit is known.

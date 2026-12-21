// expect: 480 480 1020 480
// A loop answers `Some(span)` with the span matched out of a list of tuples that stays in the arena.
// The duplicate the pattern owner takes for the result cell stays an identity copy there, so the
// owned slot kept for it holds no reference and releases none: each hit used to give up a reference
// the list's own tuple still held, and the spans were freed under the caller's list.
type Span =
    | start: Int
    | end: Int
    deriving {Eq, Show}

type Kind =
    | Entry
    | Source
    | Helper
    deriving {Eq, Show}

type Origin =
    | label: Str
    | kind: Kind
    | parent: Maybe(Str)
    deriving {Eq, Show}

let recursive slotSourceSpan (origin: Maybe(Origin)) (slot: Int) (sources: List((Maybe(Origin), Int, Span))) =
    match sources with
        | [] -> None
        | (owner, candidate, span) :: rest ->
            if candidate == slot && owner == origin
            then Some(span)
            else slotSourceSpan(origin)(slot)(rest)

let recursive sumSpans (spans: List(Span)) (acc: Int) =
    match spans with
        | [] -> acc
        | span :: rest -> sumSpans(rest)(acc + span.start + span.end)

let recursive makeSpans (n: Int) (acc: List(Span)) =
    if n == 0
    then acc
    else makeSpans(n - 1)(Span(start = n, end = n + 3) :: acc)

let recursive sourcesOf (origin: Maybe(Origin)) (spans: List(Span)) (slot: Int) =
    match spans with
        | [] -> []
        | span :: rest -> (origin, slot, span) :: sourcesOf(origin)(rest)(slot + 1)

let recursive found (origin: Maybe(Origin)) (sources: List((Maybe(Origin), Int, Span))) (slot: Int) (acc: Int) =
    if slot < 0
    then acc
    else
        match slotSourceSpan(origin)(slot)(sources) with
            | Some(span) -> found(origin)(sources)(slot - 1)(acc + span.start + span.end)
            | None -> found(origin)(sources)(slot - 1)(acc)

let lookups (spans: List(Span)) (n: Int) =
    (let origin = Some(Origin(label = "f" + Ashes.Text.fromInt(n), kind = Source, parent = None))
    in
        found(origin)(sourcesOf(origin)(spans)(0))(19)(0))

let spans = makeSpans(20)([])

let first = lookups(spans)(1)

let second = lookups(spans)(2)

Ashes.IO.print(Ashes.Text.fromInt(first) + " " + Ashes.Text.fromInt(second) + " " + Ashes.Text.fromInt(sumSpans(makeSpans(30)([]))(0)) + " " + Ashes.Text.fromInt(sumSpans(spans)(0)))

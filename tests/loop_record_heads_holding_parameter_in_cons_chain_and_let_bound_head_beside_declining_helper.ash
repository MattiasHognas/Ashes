// expect: 5 t6,t6,t2,t2,t8,t8,t1,t1,f1,f1, | t6,t2,t8,t1,g2, | h3,t4,h3,t6,h3,t2,h3,t8,h3,t1, 1000
// Records at the heads of a chain consed onto a loop's list parameter store another loop parameter
// (`fixed`) the same back edge replaces. Each chain cell is reference-counted and copies its arena
// head as it is built, the copy taking references of its own, and the arena record releases
// nothing: the retain its construction took of the parameter is withdrawn at the back edge. The same
// holds for a head a `let` binds for the successor cell alone, in a single cell or in a chain. Every
// result is read after 1,000 further allocations.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

type Note =
    | NoteAt(Int, Note)
    | NoteText(Str)

type Slot =
    | annotation: Maybe(Note)
    | owners: List(Int)

let recursive split (annotation: Maybe(Note)) (entries: List((Int, Maybe(Note)))) (matching: List((Int, Maybe(Note)))) (others: List((Int, Maybe(Note)))) =
    match entries with
        | [] -> (matching, others)
        | (index, candidate) :: rest ->
            if index % 2 == 0
            then split(annotation)(rest)((index, candidate) :: matching)(others)
            else split(annotation)(rest)(matching)((index, candidate) :: others)

let recursive twoHeads (entries: List((Int, Maybe(Note)))) (fixed: Maybe(Note)) (reversed: List(Slot)) =
    match entries with
        | [] -> reversed
        | (index, annotation) :: rest ->
            match split(annotation)(rest)([])([]) with
                | (matching, _others) -> twoHeads(matching)(annotation)(Slot(annotation = fixed, owners = [index]) :: Slot(annotation = fixed, owners = []) :: reversed)

let recursive letBound (entries: List((Int, Maybe(Note)))) (fixed: Maybe(Note)) (reversed: List(Slot)) =
    match entries with
        | [] -> reversed
        | (index, annotation) :: rest ->
            match split(annotation)(rest)([])([]) with
                | (matching, _others) ->
                    let slot = Slot(annotation = fixed, owners = [index])
                    in letBound(matching)(annotation)(slot :: reversed)

let recursive letBoundInChain (entries: List((Int, Maybe(Note)))) (fixed: Maybe(Note)) (reversed: List(Slot)) =
    match entries with
        | [] -> reversed
        | (index, annotation) :: rest ->
            match split(annotation)(rest)([])([]) with
                | (matching, _others) ->
                    let slot = Slot(annotation = fixed, owners = [index])
                    in letBoundInChain(matching)(fixed)(slot :: Slot(annotation = annotation, owners = []) :: reversed)

let recursive noteText note =
    match note with
        | NoteAt(_n, inner) -> noteText(inner)
        | NoteText(s) -> s

let recursive render slots =
    match slots with
        | [] -> ""
        | Slot { annotation = Some(note) } :: rest -> noteText(note) + "," + render(rest)
        | Slot { annotation = None } :: rest -> "-," + render(rest)

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let recursive entries n acc =
    if n == 0
    then acc
    else
        entries(n - 1)((n, NoteText("t" + Ashes.Text.fromInt(n))
        |> NoteAt(n)
        |> Some) :: acc)

let first =
    twoHeads(entries(9)([]))(Some(NoteText("f" + Ashes.Text.fromInt(1))))([])

let second =
    letBound(entries(9)([]))(Some(NoteText("g" + Ashes.Text.fromInt(2))))([])

let third =
    letBoundInChain(entries(9)([]))(Some(NoteText("h" + Ashes.Text.fromInt(3))))([])

let noise = churn(1000)([])

Ashes.IO.print(Ashes.Text.fromInt(0
|> usedThunk
|> Ashes.Text.length) + " " + render(first) + " | " + render(second) + " | " + render(third) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)))

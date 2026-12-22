// expect: 5 t2,t8,t1,g2, 1000 | t6,t2,t8,t1,f1, 1000
// A record built at the head of a cons successor stores a loop parameter (`fixed`) the same back edge
// replaces. The parameter is placed on the reference-counted heap only after the record was built, so
// the record took a pending field retain; the back edge copies the list, taking a reference of its
// own, and the arena record releases nothing: the pending retain is withdrawn. One loop also hands
// the parameter on unchanged in another arm. Both results are read after 1,000 further allocations.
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

let recursive slotsOf (entries: List((Int, Maybe(Note)))) (fixed: Maybe(Note)) (reversed: List(Slot)) =
    match entries with
        | [] -> reversed
        | (index, annotation) :: rest ->
            match split(annotation)(rest)([])([]) with
                | (matching, _others) -> slotsOf(matching)(annotation)(Slot(annotation = fixed, owners = [index]) :: reversed)

let recursive slotsOrSkip (entries: List((Int, Maybe(Note)))) (fixed: Maybe(Note)) (reversed: List(Slot)) =
    match entries with
        | [] -> reversed
        | (index, annotation) :: rest ->
            match split(annotation)(rest)([])([]) with
                | (matching, _others) ->
                    if index % 3 == 0
                    then slotsOrSkip(matching)(fixed)(reversed)
                    else slotsOrSkip(matching)(annotation)(Slot(annotation = fixed, owners = [index]) :: reversed)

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

let slots =
    slotsOf(entries(9)([]))(Some(NoteText("f" + Ashes.Text.fromInt(1))))([])

let skipped =
    slotsOrSkip(entries(9)([]))(Some(NoteText("g" + Ashes.Text.fromInt(2))))([])

let noise = churn(1000)([])

Ashes.IO.print(Ashes.Text.fromInt(0
|> usedThunk
|> Ashes.Text.length) + " " + render(skipped) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)) + " | " + render(slots) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)))

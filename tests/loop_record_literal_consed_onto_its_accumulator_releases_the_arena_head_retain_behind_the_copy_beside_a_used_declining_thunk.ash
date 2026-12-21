// expect: used! t4,t6,t2,t8,t1, 1000
// A loop conses a record literal holding a name matched out of its parameter onto its accumulator
// (`slotsOf(matching)(Slot(annotation = annotation, owners = [index]) :: reversed)`). The record is built in the
// arena with a retain of the name; the back edge copies the list onto the reference-counted heap, the copy
// taking references of its own, so the arena head's retain is released right after the copy. The result is
// read after 1,000 further allocations.
// Beside a used declining thunk.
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

let recursive slotsOf (entries: List((Int, Maybe(Note)))) (reversed: List(Slot)) =
    match entries with
        | [] -> reversed
        | (index, annotation) :: rest ->
            match split(annotation)(rest)([])([]) with
                | (matching, _others) -> slotsOf(matching)(Slot(annotation = annotation, owners = [index]) :: reversed)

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
    slotsOf(entries(9)([]))([])

let noise = churn(1000)([])

Ashes.IO.print(usedThunk(0) + " " + render(slots) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)))

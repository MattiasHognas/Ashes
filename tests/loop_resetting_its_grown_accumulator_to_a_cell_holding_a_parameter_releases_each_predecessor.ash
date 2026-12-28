// expect: s= f1, t1,f2, 2501
// A loop grows its accumulator by a record holding a loop parameter on one arm and starts it afresh
// with such a record on the other (`Slot(annotation = fixed, ..) :: []`). The fresh start is a reset
// site beside the grown ones, so the accumulator stays on the reference-counted heap and each back
// edge copies the new cell with references of its own; left in the arena, the loop kept every
// predecessor. Run over 0, 1, 2 and 3,000 entries, read after 1,000 further allocations.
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
            let even = index % 2 == 0
            in
                match split(annotation)(rest)([])([]) with
                    | (matching, _others) ->
                        match even with
                            | true -> slotsOf(matching)(annotation)(Slot(annotation = fixed, owners = [index]) :: reversed)
                            | false -> slotsOf(matching)(annotation)(Slot(annotation = fixed, owners = [index]) :: [])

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

let run (n: Int) =
    slotsOf(entries(n)([]))(Some(NoteText("f" + Ashes.Text.fromInt(n))))([])

let s0 = run(0)

let s1 = run(1)

let s2 = run(2)

let big = run(3000)

let noise = churn(1000)([])

Ashes.IO.print("s=" + render(s0) + " " + render(s1) + " " + render(s2) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(big) + Ashes.Collection.List.length(noise)))

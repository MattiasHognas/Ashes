// expect: t6,t2,t8,f1,t1,f1, 400012 1000
// A loop binds a record over a parameter with a `let`; one arm conses it onto the list
// parameter (the back edge copies the cell), the other conses it under a second record (a chain
// head copied as it is built): every read is copied, so the arena record's retain is withdrawn.
// Run 0, 1, 2 and 100,000 times; the slots are read after 1,000 further allocations.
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
                | (matching, _others) ->
                    let slot = Slot(annotation = fixed, owners = [index])
                    in
                        if index % 2 == 0
                        then slotsOf(matching)(annotation)(slot :: reversed)
                        else slotsOf(matching)(fixed)(Slot(annotation = annotation, owners = []) :: slot :: reversed)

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

let recursive countSlots n acc =
    if n == 0
    then acc
    else
        countSlots(n - 1)(acc + Ashes.Collection.List.length(slotsOf(entries(4)([]))(None)([])))

let slots =
    slotsOf(entries(9)([]))(Some(NoteText("f" + Ashes.Text.fromInt(1))))([])

let noise = churn(1000)([])

Ashes.IO.print(render(slots) + " " + Ashes.Text.fromInt(countSlots(0)(0) + countSlots(1)(0) + countSlots(2)(0) + countSlots(100000)(0)) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)))

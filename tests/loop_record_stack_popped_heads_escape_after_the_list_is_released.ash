// expect: 420 6n1616 n2828
// A loop keeps a stack of records in a list parameter it pushes onto and pops from, and the list is
// placed on the reference-counted heap so each popped cell is released at the back edge. A popped
// head that escapes takes a reference of its own: one weighed and dropped, one whose field is
// stored into another list and which is kept in a Maybe parameter, one moved onto a second stack,
// and one returned from the loop.
type Fact =
    | name: Str
    | value: Int

let fact (name: Str) (value: Int) = Fact(name = name, value = value)

let weigh (item: Fact) = Ashes.Text.byteLength(item.name) + item.value

let recursive weighStack (step: Int) (limit: Int) (facts: List(Fact)) (total: Int) =
    if step >= limit
    then total + Ashes.Collection.List.length(facts)
    else
        match step % 2 with
            | 1 ->
                let made = fact("one")(step * 2)
                in weighStack(step + 1)(limit)(made :: facts)(total + weigh(made))
            | _ ->
                match facts with
                    | [] -> weighStack(step + 1)(limit)(facts)(total)
                    | first :: rest -> weighStack(step + 1)(limit)(rest)(total + weigh(first))

let recursive keepNames (step: Int) (limit: Int) (facts: List(Fact)) (names: List(Str)) (kept: Maybe(Fact)) =
    if step >= limit
    then (names, kept)
    else
        match step % 3 with
            | 1 -> keepNames(step + 1)(limit)(fact("n" + Ashes.Text.fromInt(step))(step) :: facts)(names)(kept)
            | 2 ->
                match facts with
                    | [] -> keepNames(step + 1)(limit)(facts)(names)(kept)
                    | first :: rest -> keepNames(step + 1)(limit)(rest)(first.name :: names)(Some(first))
            | _ -> keepNames(step + 1)(limit)(facts)(names)(kept)

let recursive shuffle (step: Int) (facts: List(Fact)) (other: List(Fact)) =
    if step >= 30
    then
        match other with
            | first :: _ -> first
            | [] -> fact("empty")(0)
    else
        match step % 3 with
            | 1 -> shuffle(step + 1)(fact("n" + Ashes.Text.fromInt(step))(step) :: facts)(other)
            | 2 ->
                match facts with
                    | [] -> shuffle(step + 1)(facts)(other)
                    | first :: rest -> shuffle(step + 1)(rest)(first :: other)
            | _ ->
                match facts with
                    | [] -> shuffle(step + 1)(facts)(other)
                    | first :: rest ->
                        if first.value > 20
                        then first
                        else shuffle(step + 1)(rest)(other)

let weighed = weighStack(0)(20)([])(0)

let named =
    match keepNames(0)(20)([])([])(None) with
        | (names, Some(f)) ->
            Ashes.Text.fromInt(Ashes.Collection.List.length(names)) + f.name + Ashes.Text.fromInt(f.value)
        | (_, None) -> "none"

let shuffled =
    match shuffle(0)([])([]) with
        | Fact { name = n, value = v } -> n + Ashes.Text.fromInt(v)

Ashes.IO.print(Ashes.Text.fromInt(weighed) + " " + named + " " + shuffled)

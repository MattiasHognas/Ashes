// expect: label-28 fresh-28
// A loop pushes a helper's owned record result onto a stack it keeps in the arena (a closure
// captures each popped head) and hands on a closure reading the popped record. The record's string
// is a part of a fresh counted record released right after the helper returns. The arena cell
// holds a copy of the result and the owned result is released at the push; the closure applied
// after 1,000 further allocations still reads the copy. An unused helper returning a closure
// declines the closure gate for the program.
type Source =
    | label: Str
    | extra: Str

type Fact =
    | name: Str
    | value: Int

let thunk f x =
    given (_u) -> f(x)

let source (step: Int) = Source(label = "label-" + Ashes.Text.fromInt(step), extra = "fresh-" + Ashes.Text.fromInt(step))

let labelOf (s: Source) = s.label

let fact (name: Str) (value: Int) = Fact(name = name, value = value)

let recursive fold (step: Int) (facts: List(Fact)) (last: Int -> Str) =
    if step >= 30
    then last
    else
        match step % 3 with
            | 1 ->
                fold(step + 1)(fact(step
                |> source
                |> labelOf)(step) :: facts)(last)
            | 2 ->
                match facts with
                    | [] -> fold(step + 1)(facts)(last)
                    | first :: rest ->
                        let show =
                            given (_) -> first.name + " fresh-" + Ashes.Text.fromInt(first.value)
                        in fold(step + 1)(rest)(show)
            | _ -> fold(step + 1)(facts)(last)

let recursive churn (n: Int) (acc: Int) =
    if n == 0
    then acc
    else churn(n - 1)(acc + Ashes.Text.byteLength("x" + Ashes.Text.fromInt(n)))

let show =
    fold(0)([])(given (_) -> "none")

let total = churn(1000)(0)

match total > 0 with
    | true ->
        0
        |> show
        |> Ashes.IO.print
    | false -> Ashes.IO.print("bad")

// expect: seed-7|seed-7|no|3840
// A function binds a freshly built record, matches it in place and returns a closure keeping one
// of its fields; the kept string is read after 1,000 further allocations.
// An unused generic thunk declines closures from counted data.
import Ashes.Text
type Label =
    | text: Str
    | rest: Str

let around initial =
    (let label = Label(text = "seed-" + Ashes.Text.fromInt(initial), rest = Ashes.Text.fromInt(1000))
    in
        match label with
            | Label { text = head, rest = _ } ->
                given (x) ->
                    if x == initial
                    then head
                    else "no")

let thunk f x =
    given (_u) -> f(x)

let recursive churn i acc =
    if i >= 1000
    then acc
    else churn(i + 1)(Ashes.Text.fromInt(i * 7) :: acc)

let recursive total acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> total(acc + Ashes.Text.byteLength(x))(rest)

let check = around(7)

let noise =
    []
    |> churn(0)
    |> total(0)

let kept = check(7)

let again = check(7)

let other = check(8)

Ashes.IO.print(kept + "|" + again + "|" + other + "|" + Ashes.Text.fromInt(noise))

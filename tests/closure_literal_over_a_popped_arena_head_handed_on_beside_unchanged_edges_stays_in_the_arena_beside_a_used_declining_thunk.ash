// expect: n29980 n29983000 1000 5
// Beside a used thunk whose closure type the closure data gate declines.
// A loop pushes strings onto a stack, pops each one into a closure literal handed to the next
// iteration, and hands the closure on unchanged on its other edges. The popped heads a closure
// captures keep the stack in the arena, and the closure position with it; a literal built counted
// for that arena position was never released, with its environment and its copy of the head
// (three cells per pop). Read after 1,000 further allocations.
let recursive fold (step: Int) (facts: List(Str)) (last: Int -> Str) =
    if step >= 3000
    then last
    else
        match step % 3 with
            | 1 -> fold(step + 1)("n" + Ashes.Text.fromInt(step) :: facts)(last)
            | 2 ->
                match facts with
                    | [] -> fold(step + 1)(facts)(last)
                    | first :: rest ->
                        fold(step + 1)(rest)(given (k) -> first + Ashes.Text.fromInt(k))
            | _ -> fold(step + 1)(facts)(last)

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let f =
    fold(0)([])(given (_) -> "none")

let g =
    fold(2990)([])(given (_) -> "none")

let n = churn(1000)([])

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let usedLength =
    Unit
    |> usedThunk
    |> Ashes.Text.byteLength

Ashes.IO.print(f(0) + " " + g(3000) + " " + Ashes.Text.fromInt(n) + " " + Ashes.Text.fromInt(usedLength))

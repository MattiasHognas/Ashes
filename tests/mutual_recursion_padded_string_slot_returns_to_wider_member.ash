// expect: ../../../qqqq-a-b-c|3
// The narrower member hands the owned string on to the wider member's other string slot, and the
// padding then overwrites the slot it came from; the wider member returns it at the end. A release
// of the padded slot's value that ignored the hand-over would show as a wrong result or a poison
// crash.
let rel (root: Str) (path: Str) = "../" + path + "-" + root

let recursive go (roots: List(Str)) (path: Str) (steps: Int) =
    match roots with
        | [] -> (path, steps)
        | root :: rest ->
            path
            |> rel(root)
            |> check(rest)(path)(steps)
and check (rest: List(Str)) (path: Str) (steps: Int) (relative: Str) =
    if Ashes.Text.length(relative) > 8
    then go(rest)(relative)(steps + 1)
    else go(rest)(path)(steps + 1)

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let result = go(["a", "b", "c"])("qqqq")(0)

let count = churn(1000)([])

match result with
    | (r, n) -> Ashes.IO.print(r + "|" + Ashes.Text.fromInt(n + count - 1000))

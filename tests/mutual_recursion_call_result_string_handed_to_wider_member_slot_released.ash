// expect: ../../../qqqq-a-b-c|3|1000
// The narrower member hands the call's result in its string slot on to the wider member's string
// slot: both slots are counted together, so the result returned at the end and read after 1,000
// further allocations stays valid and every overwritten string is released.
let rel (root: Str) (path: Str) = "../" + path + "-" + root

let recursive go (roots: List(Str)) (path: Str) (steps: Int) =
    match roots with
        | [] -> path + "|" + Ashes.Text.fromInt(steps)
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

Ashes.IO.print(result + "|" + Ashes.Text.fromInt(count))

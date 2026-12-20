// expect: ../../../qqqq-a-b-c|1000|../qqqq-c;../qqqq-b;../qqqq-a;1000
// A self-recursive loop hands a call's result from one string parameter to another beside a list
// that blocks both: the two string positions are counted together. In the second loop the string
// also goes into a list parameter, so it stays in the arena; both results are read after 1,000
// further allocations.
let rel (root: Str) (path: Str) = "../" + path + "-" + root

let recursive f (which: Int) (roots: List(Str)) (path: Str) (relative: Str) =
    match which with
        | 0 ->
            match roots with
                | [] -> path
                | root :: rest ->
                    path
                    |> rel(root)
                    |> f(1)(rest)(path)
        | _ ->
            if Ashes.Text.length(relative) > 8
            then f(0)(roots)(relative)("")
            else f(0)(roots)(path)("")

let recursive g (which: Int) (roots: List(Str)) (path: Str) (kept: List(Str)) (relative: Str) =
    match which with
        | 0 ->
            match roots with
                | [] -> kept
                | root :: rest ->
                    path
                    |> rel(root)
                    |> g(1)(rest)(path)(kept)
        | _ ->
            if Ashes.Text.length(relative) > 8
            then g(0)(roots)(path)(relative :: kept)("")
            else g(0)(roots)(path)(kept)("")

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let first = f(0)(["a", "b", "c"])("qqqq")("")

let second = g(0)(["a", "b", "c"])("qqqq")([])("")

let count = churn(1000)([])

Ashes.IO.print(first + "|" + Ashes.Text.fromInt(count) + "|" + Ashes.Collection.List.foldLeft(given (acc) ->
    given (x) -> acc + x + ";")("")(second) + Ashes.Text.fromInt(count))

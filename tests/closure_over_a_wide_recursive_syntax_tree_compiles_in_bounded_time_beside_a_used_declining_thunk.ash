// expect: used! 171 1600000 0 8 20 | 171 1600000 0 8 20 1000
// Beside a used declining thunk: the thunk is only called, never stored.
// A returned closure captures a value of a recursive type with many fields that name the type again
// and none that holds a closure. The compiler asks of each captured type whether it holds one: an
// answer walked along every path of the type takes minutes, walked once per type it is immediate.
// Loops of 0, 1, 2 and 100,000 iterations keep every closure in a list, called twice after 1,000
// further allocations.
type Node =
    | Leaf(Int)
    | Named(Str)
    | Join1(Node, Node, Node)
    | Join2(Node, Node, Node)
    | Join3(Node, Node, Node)
    | Join4(Node, Node, Node)
    | Join5(Node, Node, Node)
    | Join6(Node, Node, Node)
    | Join7(Node, Node, Node)
    | Join8(Node, Node, Node)
    | Join9(Node, Node, Node)
    | Join10(Node, Node, Node)
    | Join11(Node, Node, Node)
    | Join12(Node, Node, Node)
    | Join13(Node, Node, Node)
    | Join14(Node, Node, Node)
    | Join15(Node, Node, Node)
    | Join16(Node, Node, Node)
    | Join17(Node, Node, Node)
    | Join18(Node, Node, Node)
    | Join19(Node, Node, Node)
    | Join20(Node, Node, Node)
    | Join21(Node, Node, Node)
    | Join22(Node, Node, Node)
    | Join23(Node, Node, Node)
    | Join24(Node, Node, Node)

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let recursive sum node =
    match node with
        | Leaf(n) -> n
        | Named(s) -> Ashes.Text.byteLength(s)
        | Join1(a, b, c) -> sum(a) + sum(b) + sum(c)
        | Join2(a, b, c) -> sum(a) * sum(b) + sum(c)
        | _ -> 0

let over (n: Int) =
    match (Leaf(1)
    |> Join2(Leaf(2))(Leaf(n))
    |> Join1(Leaf(n))(Named("n" + Ashes.Text.fromInt(n))), n) with
        | (node, m) ->
            given (k: Int) -> sum(node) + m + k

let recursive keep (i: Int) acc =
    if i <= 0
    then acc
    else keep(i - 1)(over(i % 7) :: acc)

let recursive total fs (acc: Int) =
    match fs with
        | [] -> acc
        | f :: rest -> total(rest)(acc + f(1))

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let kept = keep(100000)([])

let one = over(40)

let noise =
    []
    |> churn(1000)
    |> Ashes.Collection.List.length

let show u =
    Ashes.Text.fromInt(one(7)) + " " + Ashes.Text.fromInt(total(kept)(0)) + " " + Ashes.Text.fromInt(total(keep(0)([]))(0)) + " " + Ashes.Text.fromInt(total(keep(1)([]))(0)) + " " + Ashes.Text.fromInt(total(keep(2)([]))(0))

Ashes.IO.print(usedThunk(0) + " " + show(Unit) + " | " + show(Unit) + " " + Ashes.Text.fromInt(noise))

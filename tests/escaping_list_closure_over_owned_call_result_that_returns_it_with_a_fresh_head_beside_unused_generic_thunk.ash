// expect: x|5+6|4+5|3+4|2+3|1+2|y|5+6|4+5|3+4|2+3|1+2| 1000
// A closure in the list a function returns captures a let bound to a call result,
// a list of trees the closure returns under a fresh head.
// It holds an arena copy sharing nothing with the value, released at the end of its scope;
// the closure runs after 1,000 further allocations.
// Beside an unused generic thunk.
let thunk f x =
    given (_u) -> f(x)

type Tree =
    | Leaf(Str)
    | Node(Tree, Tree)

let recursive build n =
    match n with
        | 0 -> []
        | _ ->
            Node(n
            |> Ashes.Text.fromInt
            |> Leaf)(n + 1
            |> Ashes.Text.fromInt
            |> Leaf) :: build(n - 1)

let recursive render t =
    match t with
        | Leaf(s) -> s
        | Node(l, r) -> render(l) + "+" + render(r)

let recursive renderAll xs =
    match xs with
        | [] -> ""
        | t :: rest -> render(t) + "|" + renderAll(rest)

let recursive rev xs acc =
    match xs with
        | [] -> acc
        | x :: rest -> rev(rest)(x :: acc)

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let recursive sumLen xs =
    match xs with
        | [] -> 0
        | _ :: r -> 1 + sumLen(r)

let makeAll n =
    (let trees = build(n)
    in
        (given (k) -> k :: trees) :: (given (k) -> []) :: [])

let fs = makeAll(5)

let noise = churn(1000)([])

match fs with
    | f :: _ ->
        let r = f(Leaf("x"))
        in
            Ashes.IO.print(renderAll(r) + renderAll(f(Leaf("y"))) + " " + Ashes.Text.fromInt(sumLen(noise)))
    | [] -> Ashes.IO.print("none")

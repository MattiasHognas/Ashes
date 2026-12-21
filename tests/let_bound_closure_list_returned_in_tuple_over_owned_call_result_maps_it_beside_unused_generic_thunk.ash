// expect: 5+6|4+5|3+4|2+3|1+2|/5+6+!|4+5+!|3+4+!|2+3+!|1+2+!| 1000
// A let bound to a list of closures, one capturing a let bound to a call result, is returned
// inside a tuple; the closure holds an arena copy sharing nothing with the value, released at the
// end of its scope, and runs after 1,000 further allocations.
// The closure maps the trees. Beside an unused generic thunk.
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
        let fs =
            (given (k) ->
                trees
                |> Ashes.Collection.List.map(given (t) -> Node(t)(Leaf(k)))
                |> renderAll) :: (given (k) -> k) :: []
        in (renderAll(trees), fs))

let res = makeAll(5)

let noise = churn(1000)([])

match res with
    | (s, f :: _) ->
        Ashes.IO.print(s + "/" + f("!") + " " + Ashes.Text.fromInt(sumLen(noise)))
    | (s, []) -> Ashes.IO.print("none")

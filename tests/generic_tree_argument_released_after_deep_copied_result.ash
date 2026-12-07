// expect: 15 15 16 15 15 15 6000
// A tree passed to a generic parameter whose final result the caller deep-copies (the identity
// `pick`, the wrapper `wrap`) is lent as a reference-counted value and released after that copy,
// not copied into the persistent region. Each source is released right after its call; every
// result is read after 1,000 further allocations. The tuple and list results keep their own path.
type Tree =
    | Leaf
    | Node(Tree, Int, Tree)

let recursive sumT t =
    match t with
        | Leaf -> 0
        | Node(l, v, r) -> sumT(l) + v + sumT(r)

let recursive build n =
    if n <= 0
    then Leaf
    else
        Node(build(n - 1))(n)(Leaf)

let pick t = t

let pair t = (t, 1)

let wrap t = Some(t)

let listOf t = [t]

let recursive churn n acc =
    if n == 0
    then acc
    else
        churn(n - 1)(acc + sumT(build(3)))

let viaFresh =
    5
    |> build
    |> pick

let viaLet =
    (let s = build(5)
    in pick(s))

let viaPair =
    5
    |> build
    |> pair

let viaWrap =
    5
    |> build
    |> wrap

let viaList =
    5
    |> build
    |> listOf

let viaPipe =
    5
    |> build
    |> pick

let noise = churn(1000)(0)
in
    Ashes.IO.print(Ashes.Text.fromInt(sumT(viaFresh)) + " " + Ashes.Text.fromInt(sumT(viaLet)) + " " + (match viaPair with
        | (t, k) -> Ashes.Text.fromInt(sumT(t) + k)) + " " + (match viaWrap with
        | None -> "none"
        | Some(t) ->
            t
            |> sumT
            |> Ashes.Text.fromInt) + " " + (match viaList with
        | [] -> "empty"
        | t :: rest ->
            t
            |> sumT
            |> Ashes.Text.fromInt) + " " + Ashes.Text.fromInt(sumT(viaPipe)) + " " + Ashes.Text.fromInt(noise))

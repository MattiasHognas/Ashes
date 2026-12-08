// expect: 5a5 u u 1000 924
type Flow =
    | Formal(Int, List(Str))
    | Member(Int, Flow)
    | Unknown

let recursive notedFlow (node: Int) (flows: List((Int, Flow))) =
    match flows with
        | [] -> Unknown
        | (id, flow) :: rest ->
            if id == node
            then flow
            else
                if id < node
                then Unknown
                else notedFlow(node)(rest)

let recursive depth (flow: Flow) =
    match flow with
        | Formal(n, path) -> n + Ashes.Collection.List.length(path)
        | Member(_, inner) -> depth(inner)
        | _ -> 0

let recursive build (i: Int) (acc: List((Int, Flow))) =
    if i > 20
    then acc
    else build(i + 1)((i, Formal(i)(["a" + Ashes.Text.fromInt(i)])) :: acc)

let recursive churn (i: Int) (acc: List(Str)) =
    if i == 0
    then Ashes.Collection.List.length(acc)
    else churn(i - 1)("x" + Ashes.Text.fromInt(i) :: acc)

let kept =
    []
    |> build(0)
    |> notedFlow(5)

let missing =
    []
    |> build(0)
    |> notedFlow(99)

let below =
    []
    |> build(0)
    |> notedFlow(-1)

let c = churn(1000)([])

let show (flow: Flow) =
    match flow with
        | Formal(n, path) -> Ashes.Text.fromInt(n) + Ashes.Text.join(",")(path)
        | Member(_, _) -> "m"
        | Unknown -> "u"

let recursive total (n: Int) (sites: List((Int, Flow))) (sum: Int) =
    if n == 0
    then sum
    else
        total(n - 1)(sites)(sum + depth(notedFlow(n % 25)(sites)))

Ashes.IO.print(show(kept) + " " + show(missing) + " " + show(below) + " " + Ashes.Text.fromInt(c) + " " + Ashes.Text.fromInt(total(100)(build(0)([]))(0)))

// expect: [s10,s11]s1s2s3s4 1000 6300
import Ashes.Collection.Map.MapTree
type Frame =
    | Box(List(Str))
    | Mark(Str)

let nm (i: Int) = "s" + Ashes.Text.fromInt(i)

let lookup (m: MapTree(Str, List(Str))) (k: Str) =
    match Ashes.Collection.Map.getStr(k)(m) with
        | Some(v) -> v
        | None -> []

let recursive run (n: Int) (stack: List(Frame)) (m: MapTree(Str, List(Str))) (seen: List(Str)) =
    match stack with
        | Box([]) :: rest ->
            if n == 0
            then
                Box(1
                |> nm
                |> lookup(m)) :: rest
            else
                run(n - 1)(Box(n
                |> nm
                |> lookup(m)) :: Mark(nm(n)) :: rest)(m)(seen)
        | Box(x :: more) :: rest -> run(n)(Box(more) :: rest)(m)(x :: seen)
        | Mark(s) :: rest -> run(n)(rest)(m)(s :: seen)
        | [] -> run(n)([Box([])])(m)(seen)

let recursive render (frames: List(Frame)) (acc: Str) =
    match frames with
        | [] -> acc
        | Box(xs) :: rest -> render(rest)(acc + "[" + Ashes.Text.join(",")(xs) + "]")
        | Mark(s) :: rest -> render(rest)(acc + s)

let recursive buildMap (i: Int) (m: MapTree(Str, List(Str))) =
    if i == 0
    then m
    else
        m
        |> Ashes.Collection.Map.setStr(nm(i))([nm(i * 10), nm(i * 10 + 1)])
        |> buildMap(i - 1)

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)("x" + Ashes.Text.fromInt(n) :: acc)

let build (k: Int) =
    run(k)([])(buildMap(k)(Ashes.Collection.Map.empty))([])

let kept = build(4)

let c = churn(1000)([])

let recursive many (n: Int) (total: Int) =
    if n == 0
    then total
    else
        many(n - 1)(total + Ashes.Text.byteLength(render(build(6))("")))

Ashes.IO.print(render(kept)("") + " " + Ashes.Text.fromInt(c) + " " + Ashes.Text.fromInt(many(300)(0)))

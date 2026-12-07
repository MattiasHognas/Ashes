// expect: 1000 entry-1:1,0,-1 m1/entry-1 entry-2:2,1,0 n2/entry-2 entry-3:3,2,1 m3/entry-3 entry-4:4,3,2 n4/entry-4 entry-5:5,4,3 m5/entry-5 entry-6:6,5,4 n6/entry-6 entry-7:7,6,5 m7/entry-7 entry-8:8,7,6 n8/entry-8 entry-9:9,8,7 m9/entry-9 entry-10:10,9,8 n10/entry-10
// A handler whose arms all resume in tail position leaves no post pending, so the program runs
// under general reference counting. The resumed computation builds records from fresh strings and
// lists, the caller drops the handled call's inputs right after it, and the results are read only
// after a thousand further allocations.
capability Builder =
    | fresh : Int -> Entry

type Entry =
    | label: Str
    | parts: List(Int)

let build (seed: Int) (name: Str) =
    (let e = perform Builder.fresh(seed)
    in (e, name + "/" + e.label))

let handled (seed: Int) (name: Str) =
    handle build(seed)(name) with
        | Builder.fresh(n) -> resume(Entry(label = "entry-" + Ashes.Text.fromInt(n), parts = [n, n - 1, n - 2]))
        | return(r) -> r

let unwrapped (seed: Int) (name: Str) =
    handle build(seed)(name) with
        | Builder.fresh(n) -> resume(Entry(label = "entry-" + Ashes.Text.fromInt(n), parts = [n, n - 1, n - 2]))

let recursive churn (n: Int) (acc: Int) =
    if n == 0
    then acc
    else churn(n - 1)(acc + Ashes.Text.byteLength(Ashes.Text.fromInt(n) + "x"))

let render (e: Entry) =
    match e.parts with
        | a :: b :: c :: _ -> e.label + ":" + Ashes.Text.fromInt(a) + "," + Ashes.Text.fromInt(b) + "," + Ashes.Text.fromInt(c)
        | _ -> "?"

let recursive collect (n: Int) (acc: List((Entry, Str))) =
    if n == 0
    then acc
    else
        let pair =
            if n % 2 == 0
            then handled(n)("n" + Ashes.Text.fromInt(n))
            else unwrapped(n)("m" + Ashes.Text.fromInt(n))
        in collect(n - 1)(pair :: acc)

let recursive renderAll (pairs: List((Entry, Str))) (acc: Str) =
    match pairs with
        | [] -> acc
        | (e, s) :: rest -> renderAll(rest)(acc + " " + render(e) + " " + s)

let pairs = collect(10)([])

let spent = churn(1000)(0)

spent - spent + 1000
|> Ashes.Text.fromInt
|> renderAll(pairs)
|> Ashes.IO.print

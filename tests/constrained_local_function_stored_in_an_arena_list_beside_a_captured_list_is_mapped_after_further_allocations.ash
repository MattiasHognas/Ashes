// expect: 11ab! 1000
// A constrained local function capturing a string and a list, read at a concrete type into an
// annotated list (an arena cell): the closure its dictionary stage built is stored as its arena
// copy and the counted one released; the list is mapped after 1,000 further allocations.
let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let make (xs: List(Str)) (ys: List(Int)) =
    (let tag =
        match xs with
            | h :: _ -> h + "!"
            | [] -> "none"
    in
        let pairUp x = (x + x, tag, ys)
        in
            let l : List(Int -> (Int, Str, List(Int))) = [pairUp]
            in l)

let kept = make(["a" + "b"])([1, 2, 3])

let noise = churn(1000)([])

let shown =
    Ashes.Collection.List.map(given (f) ->
        match f(4) with
            | (v, t, ys) -> Ashes.Text.fromInt(v + Ashes.Collection.List.length(ys)) + t)(kept)

match shown with
    | s :: _ ->
        Ashes.IO.print(s + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)))
    | [] -> Ashes.IO.print("e")

// expect: 5 n1 n2,n1,n2 n1,lit,n1 3 2000 1000
// The loop exit arm list literal variants beside a used declining helper.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let usedLength = Ashes.Text.byteLength(usedThunk(0) + "")

type Item =
    | ItemAt(Int, Item)
    | ItemNames(Int)
    | ItemOther(Int)

let recursive mk n acc =
    if n == 0
    then acc
    else mk(n - 1)("n" + Ashes.Text.fromInt(n) :: acc)

let recursive soleOf (item: Item) =
    match item with
        | ItemAt(_span, inner) -> soleOf(inner)
        | ItemNames(k) ->
            match mk(k)([]) with
                | name :: [] -> [name]
                | a :: b :: [] -> [b, a, b]
                | _ -> []
        | _ -> []

let recursive lastTwo (item: Item) =
    match item with
        | ItemAt(_span, inner) -> lastTwo(inner)
        | ItemNames(k) ->
            match mk(k)([]) with
                | first :: rest -> [first, "lit", first]
                | [] -> ["none"]
        | _ -> []

let inner item =
    (let recursive go (it: Item) =
        match it with
            | ItemAt(_s, deeper) -> go(deeper)
            | ItemNames(k) ->
                match mk(k)([]) with
                    | name :: _ -> [name]
                    | [] -> []
            | _ -> []
    in
        Ashes.Collection.List.length(go(item)) + Ashes.Text.length(item
        |> go
        |> Ashes.Text.join("")))

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let recursive many i acc =
    if i == 0
    then acc
    else
        many(i - 1)(soleOf(ItemAt(i)(ItemNames(i % 2 + 1))) :: acc)

let a =
    ItemNames(1)
    |> ItemAt(2)
    |> ItemAt(1)
    |> soleOf

let b =
    ItemNames(2)
    |> ItemAt(1)
    |> soleOf

let c =
    ItemNames(3)
    |> ItemAt(3)
    |> lastTwo

let d =
    ItemNames(4)
    |> ItemAt(1)
    |> inner

let kept = many(1000)([])

let junk = churn(1000)([])

let total =
    Ashes.Collection.List.foldLeft(given (acc: Int) ->
        given (xs: List(Str)) -> acc + Ashes.Collection.List.length(xs))(0)(kept)

Ashes.IO.print(Ashes.Text.fromInt(usedLength) + " " + Ashes.Text.join(",")(a) + " " + Ashes.Text.join(",")(b) + " " + Ashes.Text.join(",")(c) + " " + Ashes.Text.fromInt(d) + " " + Ashes.Text.fromInt(total) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(junk)))

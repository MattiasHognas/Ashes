// expect: 47442 18893
// Closures capturing a field of a fresh record the caller drops right after building the list
type Item =
    | title: Str
    | size: Int

let item (n: Int) = Item(title = "item" + Ashes.Text.fromInt(n), size = n)

let reader (it: Item) =
    match it with
        | Item { title = t, size = s } ->
            given (k: Int) -> k + s + Ashes.Text.byteLength(t)

let recursive build (n: Int) (acc: List(Int -> Int)) =
    if n == 0
    then acc
    else
        build(n - 1)(reader(item(n)) :: acc)

let recursive noise (n: Int) (acc: Int) =
    if n == 0
    then acc
    else noise(n - 1)(acc + Ashes.Text.byteLength(Ashes.Text.fromInt(n) + "zzzzzzzzzzzzzzzz"))

let recursive apply (fs: List(Int -> Int)) (t: Int) =
    match fs with
        | [] -> t
        | f :: rest -> apply(rest)(t + f(1))

let fs = build(300)([])

let spent = noise(1000)(0)

Ashes.IO.print(Ashes.Text.fromInt(apply(fs)(0)) + " " + Ashes.Text.fromInt(spent))

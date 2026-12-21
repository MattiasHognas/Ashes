// Returned closures that stay in the arena (each calls a top-level function with a captured string)
// copy the let owners they read into their environments, so the owners are released when the let
// ends; the closures are stored in a list and a record and called after 1,000 further allocations.
// expect: item2!7z sa4+sb4!7z s5!7z item1!7y item2!7w 0
let thunk f x =
    given (_u) -> f(x)

let recursive build (n: Int) (acc: List(Str)) =
    if n == 0
    then acc
    else build(n - 1)("item" + Ashes.Text.fromInt(n) :: acc)

let firstOf (xs: List(Str)) =
    match xs with
        | [] -> "none"
        | head :: _ -> head

let recursive noise (n: Int) (acc: Int) =
    if n == 0
    then acc
    else noise(n - 1)(acc + Ashes.Text.byteLength(Ashes.Text.fromInt(n) + "zzzzzzzzzzzzzzzz"))

type Shape =
    | Dot(Str)
    | Pair(Shape, Shape)

let recursive describe (shape: Shape) =
    match shape with
        | Dot(text) -> text
        | Pair(left, right) -> describe(left) + "+" + describe(right)

type Holder =
    | label: Str
    | greet: Str -> Str

let suffix = "!" + Ashes.Text.fromInt(7)

let decorate (s: Str) = s + suffix

let mkTail (n: Int) =
    (let ys = build(n)([])
    in
        match ys with
            | [] ->
                given (name: Str) -> decorate(name)
            | _ :: rest ->
                given (name: Str) ->
                    decorate(firstOf(rest)) + name)

let mkShape (n: Int) =
    (let shape = Pair(Dot("sa" + Ashes.Text.fromInt(n)))(Dot("sb" + Ashes.Text.fromInt(n)))
    in
        given (name: Str) ->
            decorate(describe(shape)) + name)

let mkStr (n: Int) =
    (let s = "s" + Ashes.Text.fromInt(n)
    in
        if n > 100
        then
            given (name: Str) -> name
        else
            given (name: Str) -> decorate(s) + name)

let mkList (n: Int) =
    (let ys = build(n)([])
    in
        let zs = build(n - 4)([])
        in
            given (name: Str) ->
                decorate(firstOf(ys)) + name)

let recursive callAll (gs: List(Str -> Str)) (acc: Str) =
    match gs with
        | [] -> acc
        | g :: rest -> callAll(rest)(acc + g("z") + " ")

let fs = [mkTail(3), mkShape(4), mkStr(5)]

let h = Holder(label = "h", greet = mkList(7))

let last = mkTail(4)

let spent = noise(1000)(0)

Ashes.IO.print(callAll(fs)("") + h.greet("y") + " " + last("w") + " " + Ashes.Text.fromInt(spent - spent))

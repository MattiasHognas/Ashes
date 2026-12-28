// expect: used! t4,t3,t2,t1;t4,t3,t2,t1;t4,t3,t2,t1;t4,t3,t2,t1 t5x,t5x,t5,t5;t4x,t4x,t4,t4;t3x,t3x,t3,t3;t2x,t2x,t2,t2;t1x,t1x,t1,t1 t4,t2;t5,t3,t1;t4,t2;t5,t3,t1;t4,t2;t5,t3,t1; t2,t1,start1;t2,t1,start2;t2,t1,start3 2000 161 / t4,t3,t2,t1;t4,t3,t2,t1;t4,t3,t2,t1;t4,t3,t2,t1 t5x,t5x,t5,t5;t4x,t4x,t4,t4;t3x,t3x,t3,t3;t2x,t2x,t2,t2;t1x,t1x,t1,t1 t4,t2;t5,t3,t1;t4,t2;t5,t3,t1;t4,t2;t5,t3,t1; t2,t1,start1;t2,t1,start2;t2,t1,start3 2000 161
// A loop walks a counted list and hands the matched text on to a list that stays in the arena because
// a second accumulator takes it: consed once, twice, beside a cell put back on the walked list, inside
// a pair, and as a text parameter consed one turn later. The arena value holds a copy of the text, so
// neither it nor the walked list keeps a reference nobody releases. The answers are read twice.
// Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive mk n acc =
    if n == 0
    then acc
    else mk(n - 1)("t" + Ashes.Text.fromInt(n) :: acc)

let recursive weigh (xs: List(Str)) acc =
    match xs with
        | [] -> acc
        | x :: rest -> weigh(rest)(acc + Ashes.Text.byteLength(x))

let recursive weighAll (xss: List(List(Str))) acc =
    match xss with
        | [] -> acc
        | xs :: rest -> weighAll(rest)(weigh(xs)(acc) + 1)

let finish component components =
    match component with
        | [] -> components
        | _ -> component :: components

let recursive grouped (work: List(Str)) (n: Int) (component: List(Str)) (components: List(List(Str))) =
    match work with
        | name :: rest ->
            if Ashes.Text.byteLength(name) == 2
            then grouped(rest)(n)(name :: component)(components)
            else grouped(name + "" :: rest)(n)(name :: component)(components)
        | [] ->
            let finished =
                match component with
                    | [] -> components
                    | _ -> component :: components
            in
                if n == 0
                then finished
                else
                    grouped(mk(4)([]))(n - 1)([])(finished)

let recursive popped (stack: List(List(Str))) (order: List(Str)) (component: List(Str)) (components: List(List(Str))) =
    match stack with
        | [] :: rest -> popped(rest)(order)(component)(components)
        | (name :: more) :: rest -> popped(more :: rest)(order)(name :: name :: component)(components)
        | [] ->
            let finished =
                match component with
                    | [] -> components
                    | _ -> component :: components
            in
                match order with
                    | [] -> finished
                    | head :: tail -> popped([[head, head + "x"]])(tail)([])(finished)

let recursive split (work: List(Str)) (n: Int) (state: (List(Str), List(Str))) (all: List(List(Str))) =
    match work with
        | name :: rest ->
            match state with
                | (left, right) -> split(rest)(n)((right, name :: left))(all)
        | [] ->
            match state with
                | (left, right) ->
                    let finished =
                        match left with
                            | [] -> right :: all
                            | _ -> left :: right :: all
                    in
                        if n == 0
                        then finished
                        else
                            split(mk(5)([]))(n - 1)(([], []))(finished)

let recursive named (work: List(Str)) (label: Str) (n: Int) (component: List(Str)) (components: List(List(Str))) =
    match work with
        | name :: rest -> named(rest)(name)(n)(label :: component)(components)
        | [] ->
            let finished =
                match component with
                    | [] -> components
                    | _ -> component :: components
            in
                if n == 0
                then finished
                else
                    named(mk(3)([]))("start" + Ashes.Text.fromInt(n))(n - 1)([])(finished)

let noise n =
    []
    |> mk(n)
    |> Ashes.Collection.List.length

let a = grouped([])(4)([])([])

let b =
    popped([])(mk(5)([]))([])([])

let c = split([])(3)(([], []))([])

let d = named([])("first")(3)([])([])

let joined (xss: List(List(Str))) =
    xss
    |> Ashes.Collection.List.map(given (xs) -> Ashes.Text.join(",")(xs))
    |> Ashes.Text.join(";")

let line u =
    joined(a) + " " + joined(b) + " " + joined(c) + " " + joined(d) + " " + Ashes.Text.fromInt(noise(2000)) + " " + Ashes.Text.fromInt(weighAll(a)(0) + weighAll(b)(0) + weighAll(c)(0) + weighAll(d)(0))

Ashes.IO.print(usedThunk(Unit) + " " + line(0) + " / " + line(1))

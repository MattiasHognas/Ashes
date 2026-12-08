// expect: 12997 31172 16 6 1000 7 9
type Holder =
    | held: Bytes
    | tag: Int

let recursive conc (pieces: List(Bytes)) =
    match pieces with
        | [] -> Ashes.Byte.allocate(0)
        | single :: [] -> single
        | first :: rest ->
            conc([rest
            |> conc
            |> Ashes.Byte.append(first)])

let pick (flags: List(Int)) (bytes: Bytes) =
    match flags with
        | [] -> bytes
        | _ -> conc([Ashes.Byte.allocate(3)])

let pad (image: Bytes) (size: Int) =
    size
    |> Ashes.Byte.allocate
    |> Ashes.Byte.append(image)

let widen (image: Bytes) (initialized: Maybe(Bytes)) (size: Int) =
    if size == 0
    then image
    else
        match initialized with
            | None -> pad(image)(size)
            | Some(data) ->
                pad(Ashes.Byte.append(image)(data))(size)

let recursive go n acc =
    if n == 0
    then acc
    else
        let base = Ashes.Byte.allocate(n % 7 + 20)
        in
            let b = pick([1, 2])(base)
            in
                go(n - 1)(acc + Ashes.Byte.length(Ashes.Byte.append(base)(b)))

let recursive goWiden n acc =
    if n == 0
    then acc
    else
        let base = Ashes.Byte.allocate(n % 7 + 20)
        in
            goWiden(n - 1)(acc + Ashes.Byte.length(widen(base)(Some(base))(n % 3)) + Ashes.Byte.length(widen(base)(None)(0)))

let recursive churn n acc =
    if n == 0
    then acc
    else
        churn(n - 1)(Ashes.Byte.length(Ashes.Byte.allocate(n % 5 + 1)) + acc - n % 5)

let kept =
    (let holder = Holder(held = Ashes.Byte.allocate(6), tag = 1)
    in pick([])(holder.held))

let grown =
    (let holder = Holder(held = Ashes.Byte.allocate(7), tag = 2)
    in widen(holder.held)(None)(0))

let widened =
    (let holder = Holder(held = Ashes.Byte.allocate(7), tag = 3)
    in widen(holder.held)(None)(2))

let spent = churn(1000)(0)

Ashes.IO.print(Ashes.Text.fromInt(go(500)(0)) + " " + Ashes.Text.fromInt(goWiden(500)(0)) + " " + Ashes.Text.fromInt(Ashes.Byte.length(16
|> Ashes.Byte.allocate
|> pick([1])) + 13) + " " + Ashes.Text.fromInt(Ashes.Byte.length(kept)) + " " + Ashes.Text.fromInt(spent) + " " + Ashes.Text.fromInt(Ashes.Byte.length(grown)) + " " + Ashes.Text.fromInt(Ashes.Byte.length(widened)))

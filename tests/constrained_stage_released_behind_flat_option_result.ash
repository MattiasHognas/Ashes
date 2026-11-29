// expect: 5 6
let pick found key label =
    given (x) ->
        if x == key && Ashes.Trait.Show.show(label) != ""
        then found
        else found

let wrap v = Some(v)

let unwrap m =
    match m with
        | Some(v) -> v
        | None -> 0

let relay v key =
    given (x) ->
        let r =
            pick(wrap(v))(key)(key)(x)
        in unwrap(r)

let first = relay(5)(1)(1)

let second = relay(6)(2)(3)

Ashes.IO.print(Ashes.Text.fromInt(first) + " " + Ashes.Text.fromInt(second))

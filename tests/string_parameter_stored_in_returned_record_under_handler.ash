// expect: w7 len=2 checksum=500500
// The same shape as string_parameter_concatenated_and_stored_in_returned_record, called under
// a live handler: the returned record keeps the parameter's string, which stays valid after
// further allocations.
capability Note =
    | note

type Tagged =
    | name: Str
    | size: Int

let tag =
    given (label) ->
        let _ = Note.note("tag " + label)
        in
            let size = Ashes.Text.byteLength("tag " + label) - 4
            in Tagged(name = label, size = size)

let recursive churn n total =
    if n == 0
    then total
    else churn(n - 1)(total + Ashes.Text.byteLength(Ashes.Text.fromInt(n) + "x") * 0 + n)

let tagged =
    handle tag("w" + Ashes.Text.fromInt(7)) with
        | Note.note(msg) -> resume(Unit)
        | return(r) -> r

let checksum = churn(1000)(0)

Ashes.IO.print(tagged.name + " len=" + Ashes.Text.fromInt(tagged.size) + " checksum=" + Ashes.Text.fromInt(checksum))
